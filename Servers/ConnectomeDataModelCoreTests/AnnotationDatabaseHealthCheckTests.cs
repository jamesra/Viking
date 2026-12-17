using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Grpc.Health.V1;
using Grpc.Net.Client;
using gRPCAnnotationService;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Viking.DataModel.Annotation;
using Xunit;

namespace ConnectomeDataModelCoreTests
{
    /// <summary>
    /// Pins <see cref="AnnotationDatabaseHealthCheck"/> and the health endpoints Startup maps: the check is Healthy
    /// exactly when a connection to the annotation database opens; GET /health and the gRPC health service answer
    /// without a token (an unreachable database is 503 / NOT_SERVING, never 401); the GET /health reply is the
    /// prefix Deploy-AnnotationGrpc.ps1 waits for plus the status, with no server or database name in it.
    /// No real database is contacted: the unreachable server is a closed loopback port, and the reachable one is an
    /// pair of interceptors that suppress opening the connection and answer its commands.
    /// </summary>
    public class AnnotationDatabaseHealthCheckTests
    {
        private const string UnreachableConnection =
            "Server=127.0.0.1,1;Database=None;Integrated Security=True;Connect Timeout=1;TrustServerCertificate=True";

        /// <summary>Lets EF believe the connection opened, without SqlClient.</summary>
        private sealed class OpenSucceeds : DbConnectionInterceptor
        {
            public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result) =>
                InterceptionResult.Suppress();

            public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default) =>
                ValueTask.FromResult(InterceptionResult.Suppress());
        }

        /// <summary>Answers any scalar or non-query command (the existence probe CanConnect may run) without SqlClient.</summary>
        private sealed class CommandsSucceed : DbCommandInterceptor
        {
            public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default) =>
                ValueTask.FromResult(InterceptionResult<object>.SuppressWithResult(1));

            public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
                ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(0));
        }

        private static AnnotationContext Context(params IInterceptor[] interceptors) =>
            new(new DbContextOptionsBuilder<AnnotationContext>()
                .UseSqlServer(UnreachableConnection, o => o.UseNetTopologySuite())
                .AddInterceptors(interceptors)
                .Options);

        private static HealthCheckContext CheckContext(AnnotationDatabaseHealthCheck check) => new()
        {
            Registration = new HealthCheckRegistration(AnnotationDatabaseHealthCheck.Name, check, HealthStatus.Unhealthy, null)
        };

        [Fact]
        public async Task HealthyWhenTheConnectionOpens()
        {
            using var db = Context(new OpenSucceeds(), new CommandsSucceed());
            var check = new AnnotationDatabaseHealthCheck(db);

            var result = await check.CheckHealthAsync(CheckContext(check));

            Assert.Equal(HealthStatus.Healthy, result.Status);
        }

        [Fact]
        public async Task UnhealthyWithoutNamingTheServerWhenTheDatabaseIsUnreachable()
        {
            using var db = Context();
            var check = new AnnotationDatabaseHealthCheck(db);

            var result = await check.CheckHealthAsync(CheckContext(check));

            Assert.Equal(HealthStatus.Unhealthy, result.Status);
            Assert.DoesNotContain("127.0.0.1", result.Description);
            Assert.DoesNotContain("None", result.Description);
        }

        /// <summary>Every overall status is written as the prefix plus the status name, and nothing else.</summary>
        [Theory]
        [InlineData(HealthStatus.Healthy)]
        [InlineData(HealthStatus.Degraded)]
        [InlineData(HealthStatus.Unhealthy)]
        public async Task ReplyIsThePrefixAndTheStatus(HealthStatus status)
        {
            var context = new DefaultHttpContext();
            var body = new System.IO.MemoryStream();
            context.Response.Body = body;
            var entries = new Dictionary<string, HealthReportEntry>
            {
                [AnnotationDatabaseHealthCheck.Name] = new(status, "Cannot connect to the annotation database.", TimeSpan.Zero, null, null)
            };

            await AnnotationDatabaseHealthCheck.WriteReply(context, new HealthReport(entries, TimeSpan.Zero));

            Assert.Equal(AnnotationDatabaseHealthCheck.ReplyPrefix + status, System.Text.Encoding.UTF8.GetString(body.ToArray()));
            Assert.StartsWith("text/plain", context.Response.ContentType);
        }

        /// <summary>The real Startup on a test server, with an unreachable database and an issuer it never contacts.</summary>
        private static async Task<IHost> StartServiceAsync()
        {
            var host = new HostBuilder()
                .ConfigureWebHost(web => web
                    .UseTestServer()
                    .UseEnvironment(Environments.Production)
                    .ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string>
                    {
                        [gRPCAnnotationService.Startup.IdentityUrlKey] = "https://identity.invalid/",
                        [gRPCAnnotationService.Startup.AnnotationServerNameKey] = "HealthTest",
                        ["ConnectionStrings:AnnotationConnection"] = UnreachableConnection,
                    }))
                    .UseStartup<gRPCAnnotationService.Startup>())
                .Build();
            await host.StartAsync();
            return host;
        }

        [Fact]
        public async Task GetHealthAnswersWithoutATokenAnd503WhenTheDatabaseIsUnreachable()
        {
            using var host = await StartServiceAsync();
            var client = host.GetTestClient();

            var response = await client.GetAsync("/health");

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal(AnnotationDatabaseHealthCheck.ReplyPrefix + HealthStatus.Unhealthy, await response.Content.ReadAsStringAsync());
            await host.StopAsync();
        }

        [Fact]
        public async Task GrpcHealthAnswersWithoutATokenAndNotServingWhenTheDatabaseIsUnreachable()
        {
            using var host = await StartServiceAsync();
            using var channel = GrpcChannel.ForAddress(host.GetTestServer().BaseAddress,
                new GrpcChannelOptions { HttpHandler = host.GetTestServer().CreateHandler() });

            var reply = await new Health.HealthClient(channel).CheckAsync(new HealthCheckRequest());

            Assert.Equal(HealthCheckResponse.Types.ServingStatus.NotServing, reply.Status);
            await host.StopAsync();
        }
    }
}
