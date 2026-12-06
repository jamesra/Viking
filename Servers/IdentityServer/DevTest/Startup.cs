using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Duende.IdentityServer;
using Microsoft.Extensions.Hosting;

namespace DevTest
{
    public class Startup
    {
        // This method gets called by the runtime. Use this method to add services to the container.
        // For more information on how to configure your application, visit https://go.microsoft.com/fwlink/?LinkID=398940
        public void ConfigureServices(IServiceCollection services)
        {
            services.AddIdentityServer(options =>
                {
                    // Tokens carry the name clients reach this server by (host.docker.internal in the test stack).
                    string issuer = Environment.GetEnvironmentVariable("DEVTEST_ISSUER_URI");
                    if (!string.IsNullOrWhiteSpace(issuer))
                        options.IssuerUri = issuer;
                })
                .AddDeveloperSigningCredential()
                .AddInMemoryIdentityResources(Config.GetIdentityResources())
                .AddTestUsers(Config.GetTestUsers())
                .AddInMemoryApiScopes(Config.GetApiScopes())
                .AddInMemoryApiResources(Config.GetApiResources())
                .AddInMemoryClients(Config.GetClients());

            // The Permissions routes (Controllers/PermissionsController.cs) accept access tokens this server issued,
            // validated in process (no self-call over TLS), that carry Viking.Annotation like Viking's sign-in token.
            services.AddControllers();
            services.AddLocalApiAuthentication();
            services.Configure<Duende.IdentityServer.Hosting.LocalApiAuthentication.LocalApiAuthenticationOptions>(
                IdentityServerConstants.LocalApi.AuthenticationScheme,
                options => options.ExpectedScope = "Viking.Annotation");
            services.AddAuthorization(options =>
                options.AddPolicy(PermissionsPolicy, policy =>
                {
                    policy.AddAuthenticationSchemes(IdentityServerConstants.LocalApi.AuthenticationScheme);
                    policy.RequireAuthenticatedUser();
                }));
        }

        /// <summary>Authorization policy of the Permissions routes.</summary>
        public const string PermissionsPolicy = "DevTestPermissions";

        // This method gets called by the runtime. Use this method to configure the HTTP request pipeline.
        public void Configure(IApplicationBuilder app, IWebHostEnvironment env)
        {
            if (env.IsDevelopment())
            {
                app.UseDeveloperExceptionPage();
            }

            app.UseRouting();
            app.UseIdentityServer();
            app.UseAuthorization();
            app.UseEndpoints(endpoints => endpoints.MapControllers());
        }
    }
}
