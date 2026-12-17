using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Viking.DataModel.Annotation;

namespace gRPCAnnotationService
{
    /// <summary>
    /// Healthy when the service can open a connection to its annotation database (the catalog its
    /// AnnotationConnection names), checked from inside the container. Backs the unauthenticated gRPC health service
    /// and GET /health, which the deploy script polls, so the script never reads the connection string itself.
    /// </summary>
    public sealed class AnnotationDatabaseHealthCheck : IHealthCheck
    {
        /// <summary>Name of the check in the health report.</summary>
        public const string Name = "annotation-database";

        /// <summary>
        /// Start of the GET /health reply; the overall status (Healthy, Degraded, Unhealthy) follows it.
        /// Deploy-AnnotationGrpc.ps1 waits for this text followed by Healthy, so another server on the port
        /// that happens to answer 200 is not taken for the service.
        /// </summary>
        public const string ReplyPrefix = "Viking annotation service: ";

        private readonly AnnotationContext _db;

        /// <summary>Receives the request-scoped AnnotationContext the health check service resolves.</summary>
        public AnnotationDatabaseHealthCheck(AnnotationContext db) => _db = db;

        /// <summary>
        /// Healthy when a connection to the annotation database opens, otherwise Unhealthy. The description never
        /// names the server or database, and GET /health writes only the status.
        /// </summary>
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            return await _db.Database.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy()
                : new HealthCheckResult(context.Registration.FailureStatus, "Cannot connect to the annotation database.");
        }

        /// <summary>Writes <see cref="ReplyPrefix"/> and the overall status as plain text; no check details.</summary>
        public static Task WriteReply(HttpContext context, HealthReport report)
        {
            context.Response.ContentType = "text/plain; charset=utf-8";
            return context.Response.WriteAsync(ReplyPrefix + report.Status);
        }
    }
}
