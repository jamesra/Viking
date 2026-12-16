using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Claims;
using System.Threading.Tasks;
using Viking.GrpcSectionCorrectionService;
using Viking.SectionCorrection;
using Viking.SectionCorrectionServiceTypes.gRPC.V2.Protos;

namespace GrpcSectionCorrectionService.Tests
{
    /// <summary>
    /// The one-line-per-call log (<see cref="CorrectionRequestLoggingInterceptor"/>): method, volume when the request has
    /// volume_name, and the caller (authenticated name, else peer).  Runs in-process: the real interceptor on the real
    /// service over loopback HTTP/2, because <c>GetHttpContext</c> only works inside ASP.NET Core.  No SQL, no docker.
    /// </summary>
    [TestClass]
    public class CorrectionRequestLoggingInterceptorTests
    {
        const string UserHeader = "x-test-user";

        string _root;
        VolumeCorrectionCatalog _catalog;
        WebApplication _app;
        GrpcChannel _channel;
        AnnotateSectionCorrections.AnnotateSectionCorrectionsClient _client;
        RecordingLogger<CorrectionRequestLoggingInterceptor> _log;

        [TestInitialize]
        public async Task Start()
        {
            _root = Path.Combine(Path.GetTempPath(), "grpc-corr-log-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _catalog = new VolumeCorrectionCatalog(_root);
            _catalog.Load();
            _log = new RecordingLogger<CorrectionRequestLoggingInterceptor>();

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, o => o.Protocols = HttpProtocols.Http2));
            builder.Services.AddSingleton(_catalog);
            builder.Services.AddSingleton<IIdentityVolumeSource>(new StaticIdentityVolumeSource([]));
            builder.Services.AddSingleton(new AnnotationConnectionResolver(new Dictionary<string, string>(), null));
            builder.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
            builder.Services.AddSingleton(new RebuildStatusStore());
            builder.Services.AddSingleton<ILogger<SectionCorrectionsServiceV2>>(NullLogger<SectionCorrectionsServiceV2>.Instance);
            builder.Services.AddSingleton<ILogger<CorrectionRequestLoggingInterceptor>>(_log);
            builder.Services.AddGrpc(o => o.Interceptors.Add<CorrectionRequestLoggingInterceptor>());

            _app = builder.Build();
            _app.Use(async (http, next) =>
            {
                if (http.Request.Headers.TryGetValue(UserHeader, out var name))
                    http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, name.ToString())], "test", ClaimTypes.Name, ClaimTypes.Role));
                await next();
            });
            _app.MapGrpcService<SectionCorrectionsServiceV2>();
            await _app.StartAsync();

            _channel = GrpcChannel.ForAddress(_app.Urls.First());
            _client = new AnnotateSectionCorrections.AnnotateSectionCorrectionsClient(_channel);
        }

        [TestCleanup]
        public async Task Stop()
        {
            _channel.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
            _catalog.Dispose();
            Directory.Delete(_root, true);
        }

        static Metadata User(string name) => new() { { UserHeader, name } };

        string OnlyLine() => _log.Entries.Single().Message;

        [TestMethod]
        public async Task AuthenticatedCaller_IsLoggedByNameWithMethodAndVolume()
        {
            await _client.ListCorrectionSetsAsync(new ListCorrectionSetsRequest { VolumeName = "RC2" }, User("alice"));

            Assert.AreEqual(1, _log.Entries.Count);
            Assert.AreEqual(LogLevel.Information, _log.Entries[0].Level);
            Assert.AreEqual("/Viking.SectionCorrectionServiceTypes.gRPC.V2.AnnotateSectionCorrections/ListCorrectionSets volume RC2 from alice", OnlyLine());
        }

        [TestMethod]
        public async Task UnauthenticatedCaller_FallsBackToThePeerAddress()
        {
            await _client.ListCorrectionSetsAsync(new ListCorrectionSetsRequest { VolumeName = "RC2" });

            string line = OnlyLine();
            StringAssert.StartsWith(line, "/Viking.SectionCorrectionServiceTypes.gRPC.V2.AnnotateSectionCorrections/ListCorrectionSets volume RC2 from ");
            StringAssert.Contains(line, "127.0.0.1");
        }

        [TestMethod]
        public async Task BlankName_FallsBackToThePeerAddress()
        {
            await _client.ListCorrectionSetsAsync(new ListCorrectionSetsRequest { VolumeName = "RC2" }, User(" "));

            StringAssert.Contains(OnlyLine(), "127.0.0.1");
            Assert.IsFalse(OnlyLine().EndsWith("from  "), OnlyLine());
        }

        [TestMethod]
        public async Task EmptyVolume_LogsTheShortForm()
        {
            await _client.ListCorrectionSetsAsync(new ListCorrectionSetsRequest(), User("bob"));

            Assert.AreEqual("/Viking.SectionCorrectionServiceTypes.gRPC.V2.AnnotateSectionCorrections/ListCorrectionSets from bob", OnlyLine());
        }

        [TestMethod]
        public async Task RequestWithoutVolumeField_LogsTheShortForm()
        {
            // Empty has no volume_name field at all.
            await _client.GetRebuildStatusAsync(new Empty(), User("carol"));

            Assert.AreEqual("/Viking.SectionCorrectionServiceTypes.gRPC.V2.AnnotateSectionCorrections/GetRebuildStatus from carol", OnlyLine());
        }

        [TestMethod]
        public async Task Response_ReachesTheCaller_UnchangedByTheLogging()
        {
            RebuildStatus status = await _client.GetRebuildStatusAsync(new Empty(), User("dave"));

            Assert.AreEqual(RebuildStatusStore.ServiceVersion, status.ServiceVersion);
        }

        [TestMethod]
        public async Task ServiceError_Propagates_AfterTheLineIsLogged()
        {
            var request = new GetSectionCorrectionRequest { Set = new CorrectionSetId { VolumeName = "Missing", StosGroup = "None" }, Z = 1 };

            RpcException error = await Assert.ThrowsExceptionAsync<RpcException>(async () => await _client.GetSectionCorrectionAsync(request, User("erin")));

            Assert.AreEqual(StatusCode.NotFound, error.StatusCode, "the service's own status survives the interceptor");
            Assert.AreEqual(1, _log.Entries.Count, "one line, logged before the call ran");
            StringAssert.EndsWith(OnlyLine(), "/GetSectionCorrection from erin");
        }
    }
}
