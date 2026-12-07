using System;
using System.Linq;
using System.Threading.Tasks;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Viking.Identity;
using Viking.Identity.Data;
using Viking.Identity.Models;
using Viking.Identity.Server;
using Viking.Identity.Server.Standalone;
using Xunit;

namespace TestIdentityModel
{
    /// <summary>
    /// Which client store the Identity host serves clients from, with the host's own store registration
    /// (<see cref="Program.AddConfigurationStores"/>).
    /// </summary>
    public class IdentityServerClientRegistrationTests
    {
        private static ServiceProvider BuildHost(out IServiceCollection services)
        {
            var options = new VikingIdentityServerOptions
            {
                Authority = "https://identity.example/",
                Secret = "viking-secret",
                ApiSecret = "api-secret",
                MvcSecret = "mvc-secret",
                RoVikingSecret = "ro-secret",
                ApiScopes = Array.Empty<ApiScope>()
            };

            services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IPasswordHasher<ApplicationUser>, PasswordHasher<ApplicationUser>>();
            services.AddDbContext<ApplicationDbContext>(o =>
                o.UseInMemoryDatabase("ClientRegistration-" + Guid.NewGuid().ToString("N")));
            services.AddSingleton(Microsoft.Extensions.Options.Options.Create(options));

            Program.AddConfigurationStores(services.AddIdentityServer(), options);
            return services.BuildServiceProvider();
        }

        [Fact]
        public void ClientStore_IsTheVikingClientStoreAlone()
        {
            using var provider = BuildHost(out var services);
            using var scope = provider.CreateScope();

            // Duende wraps a custom store in ValidatingClientStore<T>.
            var store = scope.ServiceProvider.GetRequiredService<IClientStore>();
            var storeType = store.GetType();
            Assert.True(storeType == typeof(IdentityServerVikingClientStore) ||
                        storeType.GetGenericArguments().SequenceEqual(new[] { typeof(IdentityServerVikingClientStore) }),
                $"IClientStore resolved to {storeType}");

            // No in-memory client list is registered behind it.
            Assert.DoesNotContain(services, d => d.ServiceType == typeof(System.Collections.Generic.IEnumerable<Client>));
            // AddIdentityServer registers an empty default store first; the last registration is the one resolved.
            Assert.DoesNotContain(services, d => d.ServiceType == typeof(IClientStore) &&
                d.ImplementationType != null &&
                new[] { d.ImplementationType }.Concat(d.ImplementationType.GetGenericArguments())
                    .Any(t => t.Name == "InMemoryClientStore"));
        }

        [Fact]
        public async Task ApiClient_IsTheStoreDefinition_AndWebIsNotAClient()
        {
            using var provider = BuildHost(out _);
            using var scope = provider.CreateScope();
            var store = scope.ServiceProvider.GetRequiredService<IClientStore>();

            var api = await store.FindClientByIdAsync("api");
            Assert.NotNull(api);
            Assert.Equal(AccessTokenType.Reference, api.AccessTokenType);
            Assert.Contains(VikingUserTokenGrantValidator.VikingUserTokenGrantType, api.AllowedGrantTypes);

            Assert.Null(await store.FindClientByIdAsync("web"));
        }
    }
}
