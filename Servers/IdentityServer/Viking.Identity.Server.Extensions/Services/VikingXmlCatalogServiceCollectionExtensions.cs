using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Viking.Identity.Server.Extensions.Services
{
    public static class VikingXmlCatalogServiceCollectionExtensions
    {
        /// <summary>
        /// Registers the VikingXML fetcher (<see cref="VikingXmlMetadataService"/>, bound to the
        /// <c>VikingXmlCatalog</c> section) and <see cref="AnnotationServerCatalogSync"/>. The fetcher follows
        /// redirects itself, so it can check each hop against the private-host rules.
        /// </summary>
        public static IServiceCollection AddVikingXmlCatalog(this IServiceCollection services, IConfiguration configuration)
        {
            services.Configure<VikingXmlCatalogOptions>(configuration.GetSection(VikingXmlCatalogOptions.SectionName));
            services.AddHttpClient<VikingXmlMetadataService>()
                .ConfigurePrimaryHttpMessageHandler(() => new System.Net.Http.HttpClientHandler
                {
                    AllowAutoRedirect = false
                });
            services.AddTransient<IVikingXmlSource>(sp => sp.GetRequiredService<VikingXmlMetadataService>());
            services.AddScoped<AnnotationServerCatalogSync>();
            return services;
        }

        /// <summary>
        /// Registers <see cref="VolumeRegistrationService"/> and its <c>VolumeRegistration</c> options, with the
        /// catalog and onboarding services it creates volumes and units through. Needs ASP.NET Identity's UserManager.
        /// </summary>
        public static IServiceCollection AddVolumeRegistration(this IServiceCollection services, IConfiguration configuration)
        {
            services.AddVikingXmlCatalog(configuration);
            services.Configure<VolumeRegistrationOptions>(configuration.GetSection(VolumeRegistrationOptions.SectionName));
            services.AddScoped<ResourceProvisioningService>();
            services.AddScoped<CollaboratorOnboardingService>();
            services.AddScoped<VolumeRegistrationService>();
            return services;
        }
    }
}
