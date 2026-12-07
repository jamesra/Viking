#nullable enable annotations
using System;
using System.Net;
using System.Net.Http;

namespace Viking.Common
{
    /// <summary>
    /// Factory for creating HttpClient instances with appropriate credentials based on URI scheme.
    /// Consolidates duplicate HTTP client creation patterns across the codebase.
    /// </summary>
    public static class HttpClientFactory
    {
        /// <summary>
        /// Creates an HttpClientHandler with appropriate credentials based on the URI scheme.
        /// For HTTPS, uses the provided credentials. For HTTP, uses default credentials.
        /// </summary>
        /// <param name="uri">The URI to determine the scheme from</param>
        /// <param name="credentials">The credentials to use for HTTPS requests</param>
        /// <returns>An HttpClientHandler configured with appropriate credentials</returns>
        public static HttpClientHandler CreateHandler(Uri uri, ICredentials? credentials = null)
        {
            if (uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpClientHandler
                {
                    Credentials = credentials
                };
            }
            else
            {
                return new HttpClientHandler
                {
                    UseDefaultCredentials = true // Use the default credentials for HTTP requests
                };
            }
        }

        /// <summary>
        /// Creates an HttpClient with appropriate credentials based on the URI scheme.
        /// For HTTPS, uses the provided credentials. For HTTP, uses default credentials.
        /// </summary>
        /// <param name="uri">The URI to determine the scheme from</param>
        /// <param name="credentials">The credentials to use for HTTPS requests</param>
        /// <param name="feature">
        /// The Viking feature making the request (e.g. "ReviewFeed"), sent in the User-Agent as
        /// <c>Viking/&lt;version&gt; &lt;feature&gt;</c> so server logs can tell callers apart (Docs RC, 2026-12-06). No user data.
        /// </param>
        /// <returns>An HttpClient configured with appropriate credentials</returns>
        public static HttpClient CreateClient(Uri uri, ICredentials? credentials = null, string? feature = null)
        {
            var handler = CreateHandler(uri, credentials);
            var client = new HttpClient(handler);
            client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent(feature));
            return client;
        }

        /// <summary>
        /// <c>Viking/&lt;version&gt;</c>, followed by <paramref name="feature"/> as a product token when given. The version is the
        /// running program's assembly version.
        /// </summary>
        public static string UserAgent(string? feature)
        {
            Version? version = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version;
            string agent = "Viking/" + (version is null ? "0" : version.ToString(3));
            if (string.IsNullOrWhiteSpace(feature))
                return agent;

            // A product token may not contain spaces or separators
            char[] token = feature!.Trim().ToCharArray();
            for (int i = 0; i < token.Length; i++)
            {
                if (!char.IsLetterOrDigit(token[i]) && token[i] != '-' && token[i] != '.' && token[i] != '_')
                    token[i] = '-';
            }

            return agent + " " + new string(token);
        }
    }
}
