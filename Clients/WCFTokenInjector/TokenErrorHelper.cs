using System;
using System.Net.Http;
using System.Threading.Tasks;
using Duende.IdentityModel.Client;

namespace Viking.Tokens
{
    /// <summary>
    /// Builds user-facing messages from token endpoint errors and exceptions so login/token failures are easier to diagnose.
    /// </summary>
    public static class TokenErrorHelper
    {
        private const string CheckNetwork = "Check your network and VPN connection, then try again.";

        /// <summary>
        /// Converts a token endpoint protocol response into a single user-facing message.
        /// Uses the server's error_description when present, otherwise maps known error codes or returns Error as-is.
        /// </summary>
        /// <returns>User-facing message; never null.</returns>
        public static string ToUserMessage(ProtocolResponse response)
        {
            if (response is null)
                return "No response from server.";

            var description = response.TryGet("error_description");
            if (!string.IsNullOrWhiteSpace(description))
                return description.Trim();

            var error = response.Error;
            if (string.IsNullOrWhiteSpace(error))
                return "Unknown error.";

            return error.Trim().ToLowerInvariant() switch
            {
                "invalid_grant" => "Incorrect username or password, or the account may be locked or disabled.",
                "invalid_client" => "Authentication configuration error. Please contact support.",
                "invalid_request" => "Invalid login request. Please try again.",
                "server_error" => "The identity server is temporarily unavailable. Please try again later.",
                _ => error
            };
        }

        /// <summary>
        /// Converts an exception from token/login calls into a user-facing message.
        /// A <see cref="ServerRequestException"/> names the server the request went to; without one the message says
        /// "the server", because a sign-in step talks to several (the volume host, Identity's token and API ports).
        /// Only a real timeout is reported as "did not respond in time"; a refused, reset or failed connection says so
        /// and keeps the system's cause. HTTP status failures (for example 404) keep the server status.
        /// </summary>
        /// <returns>User-facing message; never null.</returns>
        public static string ToExceptionMessage(Exception ex)
        {
            if (ex is null)
                return "An unexpected error occurred.";

            string server = null;
            if (ex is ServerRequestException request)
            {
                server = request.Server;
                if (request.InnerException is null)
                    return request.Message;
                ex = request.InnerException;
            }

            string named = server ?? "the server";

            if (ex is TaskCanceledException || ex is TimeoutException)
                return $"{Capitalize(named)} did not respond in time. {CheckNetwork}";

            // On .NET Framework the HttpRequestException message is always "An error occurred while sending the request.";
            // the real cause (for example "Unable to connect to the remote server") is on the inner exceptions.
            string cause = InnermostMessage(ex);
            if (cause is not null && IsTimeout(cause))
                return $"{Capitalize(named)} did not respond in time. {CheckNetwork}";

            // An HttpRequestException with an inner exception never reached an HTTP status: the connection itself failed
            // (refused, reset, DNS, TLS). One without an inner exception is a status failure unless its text says otherwise.
            bool transport = ex is HttpRequestException
                ? ex.InnerException is not null || IsConnectivityFailure(ex.Message ?? string.Empty)
                : ex is System.Net.WebException || ex is System.Net.Sockets.SocketException || cause is null || IsConnectivityFailure(cause);
            if (transport)
                return cause is null
                    ? $"Could not connect to {named}. {CheckNetwork}"
                    : $"Could not connect to {named} ({cause.TrimEnd('.')}). {CheckNetwork}";

            string message = ex.Message ?? "An unexpected error occurred.";
            return server is null ? message : $"{Capitalize(server)}: {message}";
        }

        private static string Capitalize(string text) =>
            string.IsNullOrEmpty(text) || char.IsUpper(text[0]) ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);

        /// <summary>The innermost exception's message: on .NET Framework the outer ones are generic.</summary>
        private static string InnermostMessage(Exception ex)
        {
            Exception inner = ex;
            while (inner.InnerException is not null)
                inner = inner.InnerException;
            return string.IsNullOrWhiteSpace(inner.Message) ? null : inner.Message.Trim();
        }

        private static bool IsTimeout(string message)
        {
            var lower = message.ToLowerInvariant();
            return lower.Contains("timed out") || lower.Contains("timeout") || lower.Contains("canceled") || lower.Contains("cancelled");
        }

        private static bool IsConnectivityFailure(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return true;

            var lower = message.ToLowerInvariant();
            return lower.Contains("connection") || lower.Contains("refused") || lower.Contains("unable to connect") ||
                   lower.Contains("remote name could not be resolved") || lower.Contains("no such host") ||
                   lower.Contains("error occurred while sending the request");
        }
    }

    /// <summary>
    /// A failed request to a known server, so <see cref="TokenErrorHelper.ToExceptionMessage"/> can name the server the
    /// user could not reach instead of guessing. <see cref="Exception.InnerException"/> is the original failure.
    /// </summary>
    public class ServerRequestException : Exception
    {
        /// <summary>How the message names the server, e.g. "the volume host (websvc.codepharm.net)".</summary>
        public string Server { get; }

        public ServerRequestException(string server, Exception inner)
            : base($"{server}: {inner?.Message}", inner)
        {
            Server = server;
        }

        /// <summary>Wraps <paramref name="inner"/> with a server description built from <paramref name="role"/> and the URL's host.</summary>
        public static ServerRequestException For(string role, Uri url, Exception inner) =>
            new(url is null ? role : $"{role} ({url.Host})", inner);
    }
}
