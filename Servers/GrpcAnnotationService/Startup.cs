using System;
using System.Linq;
using Duende.AspNetCore.Authentication.OAuth2Introspection;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace gRPCAnnotationService
{
    /// <summary>
    /// Identity Server issues both JWTs and opaque reference tokens. A JWT always
    /// contains dots separating its three segments; a reference token never does,
    /// and has to be sent back to the introspection endpoint to be resolved.
    /// </summary>
    public static class PolicySchemeSelector
    {
        /// <summary>Name of the authentication scheme that resolves opaque reference tokens at the introspection endpoint.</summary>
        public const string IntrospectionScheme = "Introspection";

        /// <summary>Picks the authentication scheme for a request from its Authorization header.</summary>
        /// <returns>The JWT bearer scheme for a dotted token, <see cref="IntrospectionScheme"/> for a reference token, or null when the header is not a Bearer credential.</returns>
        public static string SchemeSelector(HttpContext context)
        {
            var (scheme, token) = GetSchemeAndCredential(context);

            if (!string.Equals(scheme, "Bearer", StringComparison.OrdinalIgnoreCase))
                return null;

            return token.Contains('.') ? JwtBearerDefaults.AuthenticationScheme : IntrospectionScheme;
        }

        /// <summary>Splits the Authorization header into its scheme and credential.</summary>
        public static (string Scheme, string Credential) GetSchemeAndCredential(HttpContext context)
        {
            var header = context.Request.Headers["Authorization"].FirstOrDefault();
            if (string.IsNullOrEmpty(header))
                return ("", "");

            var parts = header.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length != 2 ? ("", "") : (parts[0], parts[1]);
        }
    }

    /// <summary>
    /// AnnotationContext + JWT/introspection auth. Every mapped annotation gRPC service requires Viking.Annotation and
    /// this server's rights (VolumeRightsRequirement); only the health service and GET /health answer without a token.
    /// Do not add UseHttpsRedirection — gRPC clients will not follow it.
    /// </summary>
    public class Startup
    {
        /// <summary>Longest wait for the annotation database health check. James's decision, 2026-12-22 (q002315);
        /// keep it below the container health check's timeout.</summary>
        static readonly TimeSpan DatabaseHealthCheckTimeout = TimeSpan.FromSeconds(10);

        /// <summary>Scope a caller must hold to reach any annotation service.</summary>
        public const string AnnotationScope = "Viking.Annotation";

        private const string ProtectedScopePolicy = "protectedScope";

        /// <summary>Configuration key of the Identity issuer URL (host-wide, same in every Viking container).</summary>
        public const string IdentityUrlKey = "VIKING_IDENTITY_URL";

        /// <summary>
        /// Configuration key of this annotation server's name in Identity (e.g. RC1): the prefix of the
        /// {name}.Read/.Annotate scopes the server requires. Required; the server does not start without it.
        /// </summary>
        public const string AnnotationServerNameKey = "IdentityServer:AnnotationServerName";

        /// <summary>Configuration key of the introspection client's secret.</summary>
        public const string ClientSecretKey = "VIKING_ANNOTATION_CLIENT_SECRET";

        /// <summary>Application configuration (connection strings, IdentityServer settings).</summary>
        public IConfiguration Configuration { get; }

        private readonly IWebHostEnvironment _env;

        /// <summary>Receives the host configuration and environment from the generic host.</summary>
        public Startup(IConfiguration configuration, IWebHostEnvironment env)
        {
            Configuration = configuration;
            _env = env;
        }

        /// <summary>Registers the AnnotationContext, authentication (JWT and introspection), the scope policy, and gRPC.</summary>
        public void ConfigureServices(IServiceCollection services)
        {
            services.AddDbContext<Viking.DataModel.Annotation.AnnotationContext>(options =>
            {
                options.UseSqlServer(Configuration.GetConnectionString("AnnotationConnection"),
                                     sql => sql.UseNetTopologySuite());
                if (_env.IsDevelopment())
                {
                    options.EnableDetailedErrors();
                    options.EnableSensitiveDataLogging();
                }
            });
            services.AddScoped<ISharedStructureTypeCatalog, SqlSharedStructureTypeCatalog>();

            services.AddHttpContextAccessor();

            services.AddGrpc(options =>
            {
#if DEBUG
                options.EnableDetailedErrors = true;
#endif
            });

            // One database check behind both the gRPC health service and GET /health (Configure).
            services.AddGrpcHealthChecks()
                    .AddCheck<AnnotationDatabaseHealthCheck>(AnnotationDatabaseHealthCheck.Name,
                                                             timeout: DatabaseHealthCheckTimeout);

            // The issuer URL and the introspection client's secret use the host-wide names every Viking container
            // reads (VIKING_IDENTITY_URL, VIKING_<CLIENT>_CLIENT_SECRET); the client id and HTTP switches stay in
            // the IdentityServer section.
            var identityServer = Configuration.GetSection("IdentityServer");
            var authority = Configuration[IdentityUrlKey];
            if (string.IsNullOrWhiteSpace(authority))
                throw new InvalidOperationException($"{IdentityUrlKey} is not configured.");

            // Viking.Annotation and this server's rights ({server}.Read for reads, .Annotate for writes; see
            // VolumeRightsRequirement). Rights are enforced here, on the annotation server, not by the client.
            var volumeRights = new VolumeRightsRequirement(Configuration[AnnotationServerNameKey]);
            services.AddSingleton<IAuthorizationHandler, VolumeRightsHandler>();
            services.AddAuthorization(options =>
                options.AddPolicy(ProtectedScopePolicy,
                    policy => policy.RequireClaim("scope", AnnotationScope).AddRequirements(volumeRights)));

            services.AddAuthentication(options =>
                {
                    options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
                    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
                })
                .AddOAuth2Introspection(PolicySchemeSelector.IntrospectionScheme, options =>
                {
                    options.Authority = authority;
                    options.ClientId = identityServer["ClientId"];
                    options.ClientSecret = Configuration[ClientSecretKey];
                    // Caching is on by default (backed by HybridCache) as of Duende.AspNetCore.Authentication.OAuth2Introspection 7.x;
                    // see options.SetCacheEntryFlags to tune or disable it.
                    options.SaveToken = true;

                    // With AllowHttpMetadata (a plain-HTTP issuer), set the introspection endpoint explicitly so
                    // Duende does not require HTTPS discovery metadata. The DevTest Identity is HTTPS with a
                    // self-signed certificate (docker-compose.test-identity.yml), so the test stack leaves it false.
                    var introspectionEndpoint = identityServer["IntrospectionEndpoint"];
                    if (string.IsNullOrWhiteSpace(introspectionEndpoint) &&
                        string.Equals(identityServer["AllowHttpMetadata"], "true", StringComparison.OrdinalIgnoreCase))
                    {
                        introspectionEndpoint = authority.TrimEnd('/') + "/connect/introspect";
                    }

                    if (!string.IsNullOrWhiteSpace(introspectionEndpoint))
                        options.IntrospectionEndpoint = introspectionEndpoint;
                })
                .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    options.Authority = authority;
                    options.RequireHttpsMetadata = !string.Equals(identityServer["AllowHttpMetadata"], "true",
                        StringComparison.OrdinalIgnoreCase);
                    options.SaveToken = true;
                    options.ForwardDefaultSelector = PolicySchemeSelector.SchemeSelector;

                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateAudience = true,
                        ValidateLifetime = true,
                        ValidateIssuer = true,
                        ValidateIssuerSigningKey = true,
                        ValidateTokenReplay = true,
                        ValidAudiences = new[] { AnnotationScope, "Viking.Annotation.API" },
                        NameClaimType = "name",
                        ValidTypes = new[] { "at+jwt", "JWT" }
                    };

                    options.Events = new JwtBearerEvents
                    {
                        OnAuthenticationFailed = context =>
                        {
                            var logger = context.HttpContext.RequestServices.GetService<ILogger<Startup>>();
                            logger?.LogWarning(context.Exception, "JWT authentication failed for gRPC request");
                            return System.Threading.Tasks.Task.CompletedTask;
                        },
                        OnChallenge = context =>
                        {
                            var logger = context.HttpContext.RequestServices.GetService<ILogger<Startup>>();
                            var hasBearer = context.Request.Headers.ContainsKey("Authorization");
                            logger?.LogWarning(
                                "JWT challenge on {Path}. Authorization header present: {HasBearer}",
                                context.Request.Path, hasBearer);
                            return System.Threading.Tasks.Task.CompletedTask;
                        }
                    };
                });
        }

        /// <summary>Builds the request pipeline and maps each gRPC service behind the Viking.Annotation scope policy.</summary>
        public void Configure(IApplicationBuilder app, IWebHostEnvironment env)
        {
            if (env.IsDevelopment())
                app.UseDeveloperExceptionPage();

            // gRPC clients do not follow HTTP redirects, so nothing here redirects to HTTPS: the service
            // is served only over HTTPS.

            app.UseRouting();
            app.UseAuthentication();
            app.UseAuthorization();

            app.UseEndpoints(endpoints =>
            {
                endpoints.MapGrpcService<LocationService>().RequireAuthorization(ProtectedScopePolicy);
                endpoints.MapGrpcService<StructureService>().RequireAuthorization(ProtectedScopePolicy);
                endpoints.MapGrpcService<StructureTypeService>().RequireAuthorization(ProtectedScopePolicy);
                endpoints.MapGrpcService<PermittedStructureLinksService>().RequireAuthorization(ProtectedScopePolicy);
                endpoints.MapGrpcService<MetaDataService>().RequireAuthorization(ProtectedScopePolicy);

                // Health needs no token: it reports only whether the annotation database answers
                // (AnnotationDatabaseHealthCheck). GET /health is what Deploy-AnnotationGrpc.ps1 polls.
                endpoints.MapGrpcHealthChecksService();
                endpoints.MapHealthChecks("/health", new HealthCheckOptions
                {
                    ResponseWriter = AnnotationDatabaseHealthCheck.WriteReply
                });

                // Only the DevTest stack (docker-compose.test-identity.yml) sets TestStack__Enabled. The integration
                // tests read this before any call and refuse to run against a server that does not answer it, so a
                // test run cannot write to a production volume.
                if (Configuration.GetValue<bool>("TestStack:Enabled"))
                {
                    string database = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
                        Configuration.GetConnectionString("AnnotationConnection")).InitialCatalog;
                    endpoints.MapGet("/test-stack", context => context.Response.WriteAsJsonAsync(new { testStack = true, database }));
                }

                endpoints.MapGet("/", async context =>
                {
                    await context.Response.WriteAsync(
                        "Communication with gRPC endpoints must be made through a gRPC client. To learn how to create a client, visit: https://go.microsoft.com/fwlink/?linkid=2086909");
                });
            });
        }
    }
}
