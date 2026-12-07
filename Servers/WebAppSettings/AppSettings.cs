using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Configuration;
using UnitsAndScale;

namespace VikingWebAppSettings
{
    public static class UriExtensions
    {
        public static Uri Append(this Uri uri, params string[] paths) => new Uri(paths.Aggregate(uri.AbsoluteUri, (current, path) => string.Format("{0}/{1}", current.TrimEnd('/'), path.TrimStart('/'))));
    }

    public static class AppSettings
    {
        public static string GetApplicationSetting(string name)
        {
            // First check environment variable (convert key name to environment variable format)
            string envVarName = name.Replace(".", "_").ToUpperInvariant();
            string envValue = Environment.GetEnvironmentVariable(envVarName);
            if (!string.IsNullOrEmpty(envValue))
            {
                return envValue;
            }

            // Fall back to web.config
            if (!WebConfigurationManager.AppSettings.HasKeys())
            {
                throw new ArgumentException(name + " not configured in AppSettings or environment variables");
            }

            string setting = WebConfigurationManager.AppSettings[name];
            return setting ?? throw new ArgumentNullException(name + " not configured in AppSettings or environment variables");
        }

        public static string GetDatabaseServer() => GetApplicationSetting("DatabaseServer");

        public static string GetDatabaseCatalogName() => GetApplicationSetting("DatabaseCatalog");

        public static string GetDefaultDatabaseConnectionStringName() => GetApplicationSetting("DatabaseConnectionName");

        public static string GetIdentityServerURLString() => GetApplicationSetting("IdentityServer");

        /// <summary>
        /// Shared Identity Server client secret for token introspection. Prefers IDENTITY_SERVER_SECRET, then web.config IdentityServerClientSecret.
        /// </summary>
        public static string GetIdentityServerClientSecret()
        {
            var fromEnv = Environment.GetEnvironmentVariable("IDENTITY_SERVER_SECRET");
            if (!string.IsNullOrWhiteSpace(fromEnv))
                return fromEnv;

            var setting = WebConfigurationManager.AppSettings["IdentityServerClientSecret"];
            if (!string.IsNullOrWhiteSpace(setting))
                return setting;

            throw new ArgumentException("Identity Server client secret is not configured. Set IDENTITY_SERVER_SECRET or IdentityServerClientSecret in app settings.");
        }

        public static string GetDefaultConnectionString() => GetConnectionString(GetDefaultDatabaseConnectionStringName());

        public static string[] GetAllowedOrganizations() => GetStringList("AllowedOrganizations");

        public static string[] GetStringList(string name)
        {
            string setting = GetApplicationSetting(name);
            if (setting is null)
                return [];

            return [.. setting.Split(';').Select(s => s.Trim()).Where(s => s.Length > 0)];
        }

        public static string GetConnectionString(string name)
        {
            if (WebConfigurationManager.ConnectionStrings is null)
            {
                throw new ArgumentException("WebConfigurationManager.ConnectionStrings is null");
            }
            if (WebConfigurationManager.ConnectionStrings.Count == 0)
            {
                throw new ArgumentException("Connection string " + name + " not configured.");
            }
            if (WebConfigurationManager.ConnectionStrings[name] is null)
            {
                throw new ArgumentException("Connection string " + name + " has a null ConnectionStringSettings value");
            }

            string connectionString = WebConfigurationManager.ConnectionStrings[name].ConnectionString ?? throw new ArgumentException("Connection string " + name + " returned null ConnectionString");

            // Substitute environment variables in connection string
            // Pattern: %VARIABLE_NAME% will be replaced with environment variable value
            connectionString = Regex.Replace(connectionString, @"%([A-Z_][A-Z0-9_]*)%", match =>
            {
                string envVarName = match.Groups[1].Value;
                string envValue = Environment.GetEnvironmentVariable(envVarName);
                return envValue ?? match.Value; // Return original if env var not found
            });

            return connectionString;
        }

        public static string WebServiceURL => GetApplicationSetting("EndpointURL");

        public static string VolumeURL => GetApplicationSetting("VolumeURL");

        public static Uri VolumeURI => Uri.TryCreate(VolumeURL, UriKind.Absolute, out var uri) ? uri : null;

        public static Uri ODataURL => VolumeURI.Append("OData");

        public static System.Net.NetworkCredential EndpointCredentials
        {
            get
            {
                System.Net.NetworkCredential userCredentials = new(GetApplicationSetting("EndpointUsername"), GetApplicationSetting("EndpointPassword"));
                return userCredentials;
            }
        }

        /// <summary>
        /// The volume's scale from the X/Y/ZScaleValue and X/Y/ZScaleUnits settings. A missing setting throws, in every
        /// build: Debug builds (the *Test IIS apps) used to fall back to 2.18/2.18/90 nm, which is wrong for RC1 (70 nm
        /// sections) and silently skewed every area, volume and distance computed from it.
        /// </summary>
        public static Scale GetScale()
        {
            AxisUnits X = new(System.Convert.ToDouble(GetApplicationSetting("XScaleValue"), System.Globalization.CultureInfo.InvariantCulture),
                              GetApplicationSetting("XScaleUnits"));

            AxisUnits Y = new(System.Convert.ToDouble(GetApplicationSetting("YScaleValue"), System.Globalization.CultureInfo.InvariantCulture),
                              GetApplicationSetting("YScaleUnits"));

            AxisUnits Z = new(System.Convert.ToDouble(GetApplicationSetting("ZScaleValue"), System.Globalization.CultureInfo.InvariantCulture),
                              GetApplicationSetting("ZScaleUnits"));

            return new Scale(X, Y, Z);
        }
    }
}