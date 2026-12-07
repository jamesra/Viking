using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using Viking.Identity.Server;
using Xunit;

namespace TestIdentityModel
{
    /// <summary>
    /// Configured redirect URIs replace the defaults. Configuration binding appends to an array it finds filled, so a
    /// default must not be in the bound property, or it could never be removed.
    /// </summary>
    public class RedirectUriOptionsTests
    {
        private static VikingIdentityServerOptions Bind(Dictionary<string, string> values) =>
            new ConfigurationBuilder().AddInMemoryCollection(values).Build()
                .GetSection(nameof(VikingIdentityServerOptions)).Get<VikingIdentityServerOptions>()
            ?? new VikingIdentityServerOptions();

        [Fact]
        public void ConfiguredGalleryCallback_ReplacesTheDefault()
        {
            var options = Bind(new Dictionary<string, string>
            {
                ["VikingIdentityServerOptions:GalleryTemRedirectUris:0"] = "https://gallery-tem.example/callback"
            });
            Assert.Equal(new[] { "https://gallery-tem.example/callback" }, options.GalleryTemRedirectUrisOrDefault());
            Assert.Equal(VikingIdentityServerOptions.DefaultGallerySemRedirectUris, options.GallerySemRedirectUrisOrDefault());
        }

        [Fact]
        public void NothingConfigured_UsesTheDefaults()
        {
            var options = Bind(new Dictionary<string, string> { ["VikingIdentityServerOptions:Authority"] = "https://id.example/" });
            Assert.Equal(VikingIdentityServerOptions.DefaultGalleryTemRedirectUris, options.GalleryTemRedirectUrisOrDefault());
            Assert.Equal(VikingIdentityServerOptions.DefaultSbfsemToolsRedirectUris, options.SbfsemToolsRedirectUrisOrDefault());
            Assert.Equal(VikingIdentityServerOptions.DefaultSbfsemToolsPostLogoutRedirectUris, options.SbfsemToolsPostLogoutRedirectUrisOrDefault());
        }

        [Fact]
        public void ConfiguredSbfsemCallbacks_ReplaceTheDefaults()
        {
            var options = Bind(new Dictionary<string, string>
            {
                ["VikingIdentityServerOptions:SbfsemToolsRedirectUris:0"] = "https://tools.example/auth/callback"
            });
            Assert.Equal(new[] { "https://tools.example/auth/callback" }, options.SbfsemToolsRedirectUrisOrDefault());
        }
    }
}
