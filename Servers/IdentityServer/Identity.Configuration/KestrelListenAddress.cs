using System;
using System.Net;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;

namespace Viking.Identity.Server
{
    /// <summary>
    /// The address an Identity app (issuer, WebApi, management site) listens on, from an optional setting
    /// (IDENTITY_STANDALONE_LISTEN_ADDRESS, IDENTITY_WEBAPI_LISTEN_ADDRESS, IDENTITY_MANAGEMENT_LISTEN_ADDRESS).
    /// A host can then keep a port off the network, e.g. 127.0.0.1 when only a proxy on the same host calls it.
    /// </summary>
    public static class KestrelListenAddress
    {
        public const string StandaloneSetting = "IDENTITY_STANDALONE_LISTEN_ADDRESS";
        public const string WebApiSetting = "IDENTITY_WEBAPI_LISTEN_ADDRESS";
        public const string ManagementSetting = "IDENTITY_MANAGEMENT_LISTEN_ADDRESS";

        /// <summary>
        /// Reads <paramref name="settingName"/>: unset or empty means every address (ListenAnyIP); otherwise an IP
        /// address (127.0.0.1 for the loopback only).
        /// </summary>
        /// <returns>The address, or null for every address.</returns>
        /// <exception cref="InvalidOperationException">The value is not an IP address.</exception>
        public static IPAddress Read(IConfiguration configuration, string settingName)
        {
            string value = configuration[settingName]?.Trim();
            if (string.IsNullOrEmpty(value))
                return null;

            if (!IPAddress.TryParse(value, out var address))
                throw new InvalidOperationException(
                    $"{settingName}='{value}' is not an IP address. Leave it empty to listen on every address, or give one address such as 127.0.0.1.");

            return address;
        }

        /// <summary>
        /// Adds the HTTPS listener for <paramref name="port"/> on the address <paramref name="settingName"/> names.
        /// </summary>
        public static void Listen(KestrelServerOptions options, IConfiguration configuration, string settingName, int port,
            Action<ListenOptions> configure)
        {
            IPAddress address = Read(configuration, settingName);
            if (address is null)
                options.ListenAnyIP(port, configure);
            else
                options.Listen(address, port, configure);
        }
    }
}
