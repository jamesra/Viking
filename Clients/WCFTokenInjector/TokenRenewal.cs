using System;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Duende.IdentityModel.Client;

namespace Viking.Tokens
{
    /// <summary>
    /// Keeps the annotation service's sign-in token current: renews it before it expires, so a session longer than the
    /// token's lifetime keeps working. Install the token with <see cref="Install"/> instead of setting
    /// <see cref="TokenInjector.BearerToken"/> directly.
    /// <list type="bullet">
    /// <item>With a password sign-in the token renews itself in the background (<see cref="Install"/>'s renewer).</item>
    /// <item>Without one (a launch link from another tool) the host asks the user to sign in again
    /// (<see cref="InteractiveRenewer"/>), once when renewal is due and once more when the token has expired.</item>
    /// </list>
    /// A failed renewal keeps the current token and tries again a minute later. Nothing here touches unsaved work.
    /// </summary>
    public static class TokenRenewal
    {
        /// <summary>Renews the token; null or an error response means it could not.</summary>
        public delegate Task<TokenResponse> Renewer(CancellationToken cancel);

        /// <summary>
        /// Asks the user to sign in again (the host shows a window on its UI thread) and returns the new token with a
        /// renewer for later renewals, or (null, null) when the user declined. <paramref name="expiresAtUtc"/> is when the
        /// current token expires.
        /// </summary>
        public delegate Task<(TokenResponse token, Renewer renewer)> InteractiveSignIn(DateTime expiresAtUtc, CancellationToken cancel);

        /// <summary>How often the clock is checked; also bounds the delay after a sleep or a failed renewal.</summary>
        public static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(30);

        /// <summary>How long a call made with an expired token waits for an automatic renewal.</summary>
        public static readonly TimeSpan SendWait = TimeSpan.FromSeconds(15);

        /// <summary>Set by the host; used when no automatic renewer is installed.</summary>
        public static InteractiveSignIn InteractiveRenewer { get; set; }

        /// <summary>Raised (on a worker thread) with each renewed token, so the host can update its own copy.</summary>
        public static event Action<TokenResponse> Renewed;

        private static readonly object Gate = new();
        private static Renewer automatic;
        private static DateTime? expiresAtUtc;
        private static DateTime? renewAtUtc;
        private static DateTime nextAttemptUtc = DateTime.MinValue;
        private static int askedCount;
        private static Task running;
        private static Timer timer;

        /// <summary>
        /// Publishes <paramref name="token"/> for the annotation service and schedules its renewal: by
        /// <paramref name="renewer"/> in the background, or by <see cref="InteractiveRenewer"/> when it is null.
        /// </summary>
        public static void Install(TokenResponse token, Renewer renewer)
        {
            lock (Gate)
            {
                TokenInjector.BearerToken = token;
                automatic = renewer;
                expiresAtUtc = TokenLifetime.ExpiresAtUtc(token?.AccessToken, token?.ExpiresIn ?? 0, DateTime.UtcNow);
                renewAtUtc = expiresAtUtc.HasValue ? TokenLifetime.RenewAtUtc(DateTime.UtcNow, expiresAtUtc.Value) : null;
                nextAttemptUtc = DateTime.MinValue;
                askedCount = 0;
                timer ??= new Timer(_ => Tick(), null, CheckInterval, CheckInterval);
            }

            Trace.WriteLine($"[TokenRenewal] Token installed; audience {TokenLifetime.Audiences(token?.AccessToken)}, expires {expiresAtUtc:u}, renews {renewAtUtc:u}, " +
                            (renewer is null ? "by asking the user." : "automatically."));
        }

        /// <summary>
        /// Called before each annotation service call: when the token has already expired (for example after the computer
        /// slept) and it renews itself, waits up to <see cref="SendWait"/> for the renewal so the call goes out signed in.
        /// </summary>
        internal static void BeforeSend()
        {
            lock (Gate)
            {
                // A renewal that failed less than a minute ago is not retried here, so an unreachable Identity server
                // delays at most one call a minute.
                if (automatic is null || !expiresAtUtc.HasValue || DateTime.UtcNow < expiresAtUtc.Value)
                    return;
            }

            Task wait = Tick();
            try
            {
                wait?.Wait(SendWait);
            }
            catch (AggregateException)
            {
                // Logged by the renewal; the call goes out with the token it has.
            }
        }

        /// <summary>Starts a renewal when one is due and none is running; returns the running renewal, if any.</summary>
        private static Task Tick()
        {
            lock (Gate)
            {
                if (running is { IsCompleted: false })
                    return running;

                DateTime now = DateTime.UtcNow;
                TokenLifetime.Action action = TokenLifetime.Next(now, renewAtUtc, expiresAtUtc, nextAttemptUtc,
                    automatic is not null, InteractiveRenewer is not null, askedCount);
                switch (action)
                {
                    case TokenLifetime.Action.Renew:
                        Renewer renew = automatic;
                        running = Task.Run(() => RenewAutomaticallyAsync(renew));
                        return running;
                    case TokenLifetime.Action.Ask:
                        askedCount++;
                        InteractiveSignIn ask = InteractiveRenewer;
                        DateTime expires = expiresAtUtc ?? now;
                        running = Task.Run(() => AskAsync(ask, expires));
                        return running;
                    default:
                        return null;
                }
            }
        }

        private static async Task RenewAutomaticallyAsync(Renewer renew)
        {
            TokenResponse token = null;
            try
            {
                using CancellationTokenSource cancel = new(TimeSpan.FromMinutes(2));
                token = await renew(cancel.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[TokenRenewal] Renewal failed: {ex.GetType().Name}: {ex.Message}");
            }

            Apply(token, renew);
        }

        private static async Task AskAsync(InteractiveSignIn ask, DateTime expires)
        {
            try
            {
                (TokenResponse token, Renewer renewer) = await ask(expires, CancellationToken.None).ConfigureAwait(false);
                if (token is null)
                {
                    Trace.WriteLine("[TokenRenewal] The user did not sign in again.");
                    return;
                }

                Apply(token, renewer);
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[TokenRenewal] Sign-in again failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>Installs a renewed token, or schedules the next attempt when there is none.</summary>
        private static void Apply(TokenResponse token, Renewer renewer)
        {
            if (token is null || token.IsError || string.IsNullOrEmpty(token.AccessToken))
            {
                lock (Gate)
                    nextAttemptUtc = DateTime.UtcNow + TimeSpan.FromMinutes(1);
                Trace.WriteLine($"[TokenRenewal] No new token ({token?.Error ?? "none"}); keeping the current one and retrying in a minute.");
                return;
            }

            Install(token, renewer);
            Renewed?.Invoke(token);
        }

        /// <summary>Forgets the token and its renewal (sign-out, tests).</summary>
        public static void Reset()
        {
            lock (Gate)
            {
                timer?.Dispose();
                timer = null;
                automatic = null;
                expiresAtUtc = null;
                renewAtUtc = null;
                nextAttemptUtc = DateTime.MinValue;
                askedCount = 0;
                running = null;
            }
        }
    }

    /// <summary>When a token expires and when to renew it; pure, so it can be tested without a clock or a server.</summary>
    public static class TokenLifetime
    {
        /// <summary>What <see cref="TokenRenewal"/> does on a clock check.</summary>
        public enum Action { None, Renew, Ask }

        /// <summary>Renewal starts this long before expiry at least...</summary>
        public static readonly TimeSpan MinLead = TimeSpan.FromMinutes(1);

        /// <summary>...or this share of the token's lifetime before expiry, whichever is longer (12 minutes of an hour).</summary>
        public const double LeadShare = 0.2;

        /// <summary>
        /// The token's expiry: the JWT's <c>exp</c> claim when it can be read, else <paramref name="nowUtc"/> plus
        /// <paramref name="expiresInSeconds"/>; null when neither is known (then nothing is renewed).
        /// </summary>
        public static DateTime? ExpiresAtUtc(string accessToken, int expiresInSeconds, DateTime nowUtc)
        {
            if (TryReadExp(accessToken, out DateTime exp))
                return exp;
            return expiresInSeconds > 0 ? nowUtc.AddSeconds(expiresInSeconds) : null;
        }

        /// <summary>When to renew a token installed at <paramref name="installedUtc"/> that expires at <paramref name="expiresAtUtc"/>.</summary>
        public static DateTime RenewAtUtc(DateTime installedUtc, DateTime expiresAtUtc)
        {
            TimeSpan lifetime = expiresAtUtc - installedUtc;
            if (lifetime <= TimeSpan.Zero)
                return installedUtc;

            TimeSpan lead = TimeSpan.FromTicks(Math.Max(MinLead.Ticks, (long)(lifetime.Ticks * LeadShare)));
            return lead >= lifetime ? installedUtc : expiresAtUtc - lead;
        }

        /// <summary>
        /// The action due at <paramref name="nowUtc"/>. Automatic renewal runs from <paramref name="renewAtUtc"/> on, not
        /// before <paramref name="nextAttemptUtc"/> (a minute after a failure). Without it the user is asked at most twice
        /// per token: once when renewal is due and once after the token has expired.
        /// </summary>
        public static Action Next(DateTime nowUtc, DateTime? renewAtUtc, DateTime? expiresAtUtc, DateTime nextAttemptUtc,
            bool hasAutomatic, bool canAsk, int askedCount)
        {
            if (!renewAtUtc.HasValue || nowUtc < renewAtUtc.Value || nowUtc < nextAttemptUtc)
                return Action.None;
            if (hasAutomatic)
                return Action.Renew;
            if (!canAsk)
                return Action.None;

            bool expired = expiresAtUtc.HasValue && nowUtc >= expiresAtUtc.Value;
            return askedCount == 0 || (askedCount == 1 && expired) ? Action.Ask : Action.None;
        }

        /// <summary>Reads the <c>exp</c> claim (seconds since 1970, UTC) from a JWT's payload without validating it.</summary>
        internal static bool TryReadExp(string jwt, out DateTime expUtc)
        {
            expUtc = default;
            if (!TryReadPayload(jwt, out JsonElement payload) ||
                !payload.TryGetProperty("exp", out JsonElement exp) || !exp.TryGetInt64(out long seconds))
                return false;

            expUtc = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds);
            return true;
        }

        /// <summary>
        /// The signed-in user's name from a JWT (<c>preferred_username</c>, <c>name</c>, then <c>sub</c>), for the
        /// sign-in-again window; null when unreadable.
        /// </summary>
        public static string UserName(string jwt)
        {
            if (!TryReadPayload(jwt, out JsonElement payload))
                return null;
            foreach (string claim in new[] { "preferred_username", "name", "sub" })
            {
                if (payload.TryGetProperty(claim, out JsonElement value) && value.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(value.GetString()))
                    return value.GetString();
            }

            return null;
        }

        /// <summary>
        /// The JWT's <c>aud</c> claim (one value or a list), comma-separated, for the sign-in trace that shows which audience
        /// the annotation service must accept; "(none)" when unreadable.
        /// </summary>
        public static string Audiences(string jwt)
        {
            if (!TryReadPayload(jwt, out JsonElement payload) || !payload.TryGetProperty("aud", out JsonElement aud))
                return "(none)";
            return aud.ValueKind switch
            {
                JsonValueKind.String => aud.GetString(),
                JsonValueKind.Array => string.Join(", ", System.Linq.Enumerable.Select(aud.EnumerateArray(), a => a.ToString())),
                _ => "(none)",
            };
        }

        private static bool TryReadPayload(string jwt, out JsonElement payload)
        {
            payload = default;
            string[] parts = jwt?.Split('.');
            if (parts is null || parts.Length < 2)
                return false;

            try
            {
                string b64 = parts[1].Replace('-', '+').Replace('_', '/');
                b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
                payload = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(b64))).RootElement.Clone();
                return payload.ValueKind == JsonValueKind.Object;
            }
            catch (Exception ex) when (ex is FormatException or JsonException or ArgumentException)
            {
                return false;
            }
        }
    }
}
