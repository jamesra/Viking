using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Grpc.AspNetCore.Server;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace gRPCAnnotationService
{
    /// <summary>
    /// The caller must hold this annotation server's rights, carried as token scopes named for the server:
    /// <c>{server}.Read</c>, <c>{server}.Annotate</c>, <c>{server}.Review</c> or <c>{server}.admin</c>. Identity issues a
    /// scope only when the user holds that right on the server (UserScopeTokenRequestValidator), and Viking.Tokens asks
    /// for every right the user holds, so the scopes are the user's rights on this volume.
    /// A read needs any of them; anything that is not a read (create, update, delete, merge, split) needs Annotate,
    /// Review or admin, as the WCF AnnotationService demands Annotate/Review for writes.
    /// </summary>
    public sealed class VolumeRightsRequirement : IAuthorizationRequirement
    {
        /// <summary>Scope prefix: the server's Identity resource name with spaces as '-' (Viking.Common.ResourceScopeNames).</summary>
        public string ScopePrefix { get; }

        public VolumeRightsRequirement(string serverName)
        {
            if (string.IsNullOrWhiteSpace(serverName))
                throw new InvalidOperationException(
                    $"{Startup.AnnotationServerNameKey} is not configured: set it to this annotation server's name in Identity " +
                    "(e.g. RC1), whose {name}.Read/.Annotate scopes the server requires.");
            ScopePrefix = serverName.Trim().Replace(' ', '-');
        }

        /// <summary>Rights that allow reads.</summary>
        public static readonly IReadOnlyCollection<string> ReadRights = new[] { "Read", "Annotate", "Review", "admin" };

        /// <summary>Rights that allow writes.</summary>
        public static readonly IReadOnlyCollection<string> WriteRights = new[] { "Annotate", "Review", "admin" };

        /// <summary>
        /// True for an RPC that only reads: Get*, Stream*, NumberOfLocations and Scale. Every other RPC counts as a
        /// write, so a new RPC needs write rights until it is named here.
        /// </summary>
        public static bool IsRead(string methodName) =>
            methodName.StartsWith("Get", StringComparison.Ordinal) ||
            methodName.StartsWith("Stream", StringComparison.Ordinal) ||
            methodName is "NumberOfLocations" or "Scale";

        /// <summary>The rights among <paramref name="user"/>'s scope claims for this server (a claim may hold several, space separated).</summary>
        public IEnumerable<string> RightsOf(ClaimsPrincipal user) =>
            user.FindAll("scope")
                .SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .Where(s => s.Length > ScopePrefix.Length + 1 &&
                            s[ScopePrefix.Length] == '.' &&
                            s.StartsWith(ScopePrefix, StringComparison.OrdinalIgnoreCase))
                .Select(s => s.Substring(ScopePrefix.Length + 1));

        /// <summary>True when <paramref name="user"/> may call the RPC named <paramref name="methodName"/>.</summary>
        public bool Allows(ClaimsPrincipal user, string methodName)
        {
            var needed = IsRead(methodName) ? ReadRights : WriteRights;
            return RightsOf(user).Any(r => needed.Contains(r, StringComparer.OrdinalIgnoreCase));
        }
    }

    /// <summary>Checks <see cref="VolumeRightsRequirement"/> against the gRPC method the request is routed to.</summary>
    public sealed class VolumeRightsHandler : AuthorizationHandler<VolumeRightsRequirement>
    {
        private readonly ILogger<VolumeRightsHandler> _logger;

        public VolumeRightsHandler(ILogger<VolumeRightsHandler> logger) => _logger = logger;

        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, VolumeRightsRequirement requirement)
        {
            var method = (context.Resource as HttpContext)?.GetEndpoint()?.Metadata.GetMetadata<GrpcMethodMetadata>()?.Method;
            if (method == null)
                return Task.CompletedTask; // not a gRPC method: no rights to grant

            if (requirement.Allows(context.User, method.Name))
                context.Succeed(requirement);
            else
                _logger.LogInformation("{Method} refused: {User} holds {Rights} on {Server}; it needs {Needed}",
                    method.FullName, context.User.Identity?.Name ?? context.User.FindFirst("sub")?.Value ?? "(unknown)",
                    string.Join(",", requirement.RightsOf(context.User).DefaultIfEmpty("no rights")), requirement.ScopePrefix,
                    VolumeRightsRequirement.IsRead(method.Name) ? "Read" : "Annotate");
            return Task.CompletedTask;
        }
    }
}
