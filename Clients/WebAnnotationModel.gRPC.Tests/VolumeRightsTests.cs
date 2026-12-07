using System.IO;
using System.Threading.Tasks;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.Extensions.Configuration;
using NUnit.Framework;
using Viking.AnnotationServiceTypes.gRPC.V1.Protos;

namespace WebAnnotationModel.gRPC.Tests
{
    /// <summary>
    /// The annotation server enforces the user's rights on its volume (VolumeRightsRequirement): a read needs
    /// AnnotationTest.Read (or higher), a write AnnotationTest.Annotate (or higher). Viking.Annotation alone reaches
    /// nothing. The writes here are empty UpdateStructureTypes calls, so a pass changes no data.
    /// </summary>
    [TestFixture]
    [Category(TestStackGuard.LiveServerCategory)]
    public class VolumeRightsTests
    {
        private IConfiguration _config;
        private string _grpcUrl;

        [OneTimeSetUp]
        public void SetUp()
        {
            _config = new ConfigurationBuilder()
                .SetBasePath(Directory.GetCurrentDirectory())
                .AddJsonFile("appsettings.json", optional: false)
                .AddEnvironmentVariables()
                .Build();
            _grpcUrl = _config["GrpcServer:Endpoint"];
            TestStackGuard.EnsureDevTestStack(_config, _grpcUrl);
        }

        private async Task<(AnnotateStructureTypes.AnnotateStructureTypesClient Client, Metadata Auth, GrpcChannel Channel)> ClientWithScopeAsync(string scope)
        {
            var token = await AnnotationStoresTestHost.RequestAccessTokenAsync(
                _config["IdentityServer:Endpoint"],
                _config.GetSection("IdentityClient").Get<IdentityClientSettings>(),
                _config.GetSection("TestIdentity").Get<UserIdentity>(),
                _config,
                scope);
            var channel = GrpcChannel.ForAddress(_grpcUrl, new GrpcChannelOptions { HttpHandler = TestServerTls.CreateHandler(_config) });
            return (new AnnotateStructureTypes.AnnotateStructureTypesClient(channel),
                    new Metadata { { "Authorization", $"Bearer {token}" } },
                    channel);
        }

        private static StatusCode StatusOf(System.Func<Task> call)
        {
            try
            {
                call().GetAwaiter().GetResult();
                return StatusCode.OK;
            }
            catch (RpcException e)
            {
                return e.StatusCode;
            }
        }

        [Test]
        public async Task NoVolumeRights_ReadIsDenied()
        {
            var (client, auth, channel) = await ClientWithScopeAsync("openid Viking.Annotation");
            using (channel)
                Assert.That(StatusOf(async () => await client.GetStructureTypesAsync(new GetStructureTypesRequest(), auth)),
                    Is.EqualTo(StatusCode.PermissionDenied));
        }

        [Test]
        public async Task ReadRight_ReadsButCannotWrite()
        {
            var (client, auth, channel) = await ClientWithScopeAsync("openid Viking.Annotation AnnotationTest.Read");
            using (channel)
            {
                Assert.That(StatusOf(async () => await client.GetStructureTypesAsync(new GetStructureTypesRequest(), auth)),
                    Is.EqualTo(StatusCode.OK));
                Assert.That(StatusOf(async () => await client.UpdateAsync(new UpdateStructureTypesRequest(), auth)),
                    Is.EqualTo(StatusCode.PermissionDenied));
            }
        }

        [Test]
        public async Task AnnotateRight_Writes()
        {
            var (client, auth, channel) = await ClientWithScopeAsync("openid Viking.Annotation AnnotationTest.Annotate");
            using (channel)
            {
                Assert.That(StatusOf(async () => await client.GetStructureTypesAsync(new GetStructureTypesRequest(), auth)),
                    Is.EqualTo(StatusCode.OK));
                Assert.That(StatusOf(async () => await client.UpdateAsync(new UpdateStructureTypesRequest(), auth)),
                    Is.EqualTo(StatusCode.OK));
            }
        }
    }
}
