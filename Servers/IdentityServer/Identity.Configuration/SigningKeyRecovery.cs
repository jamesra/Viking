using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Duende.IdentityServer.Services.KeyManagement;
using Duende.IdentityServer.Stores;
using Microsoft.Extensions.DependencyInjection;
using Serilog;

namespace Viking.Identity.Server
{
    /// <summary>
    /// Drops IdentityServer signing keys that can no longer be unwrapped and asks Duende to
    /// create a replacement, unless none can be unwrapped (review q001094: a wrong key ring
    /// must not delete the keys a running Identity server uses). Called from Standalone startup
    /// after the persisted-grant database is migrated, before the host listens.
    /// </summary>
    public static class SigningKeyRecovery
    {
        /// <summary>
        /// Loads every stored signing key, deletes those whose data-protection key is missing
        /// from the ring, then ensures a current signing key exists. Readable keys are left
        /// in place. Tokens signed by a deleted key stop validating and clients must sign in again.
        /// When no stored key is readable nothing is deleted (see <see cref="RemoveUnreadableSigningKeysAsync"/>).
        /// </summary>
        /// <param name="services">A scope that can resolve the operational signing-key store.</param>
        public static void RemoveUnreadableSigningKeys(IServiceProvider services)
        {
            ArgumentNullException.ThrowIfNull(services);
            // Startup may have a sync context; don't block it while the store awaits SQL.
            Task.Run(() => RemoveUnreadableSigningKeysAsync(services, Log.Logger)).GetAwaiter().GetResult();
        }

        /// <summary>
        /// Deletes the stored signing keys that cannot be unwrapped, but only when at least one
        /// stored key can. When every key is unreadable the ring is far more likely to be the
        /// wrong one (a second host started with another ring) than lost, and deleting would sign
        /// everyone out of the Identity server that still uses those keys; so nothing is deleted
        /// and an error is logged. A ring that really is lost is recovered by deleting the keys by hand.
        /// </summary>
        /// <param name="services">A scope that can resolve the operational signing-key store.</param>
        /// <param name="log">Where warnings and the all-unreadable error go.</param>
        /// <returns>The number of keys deleted.</returns>
        public static async Task<int> RemoveUnreadableSigningKeysAsync(IServiceProvider services, ILogger log)
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(log);
            var store = services.GetService<ISigningKeyStore>();
            var protector = services.GetService<ISigningKeyProtector>();
            if (store == null || protector == null)
            {
                log.Information("Signing-key recovery skipped; key management is not registered.");
                return 0;
            }

            var keys = await store.LoadKeysAsync().ConfigureAwait(false);
            if (keys == null)
            {
                return 0;
            }

            var unreadable = new List<(string Id, Exception Error)>();
            var readable = 0;
            foreach (var key in keys)
            {
                if (key == null || string.IsNullOrEmpty(key.Id))
                {
                    continue;
                }

                try
                {
                    protector.Unprotect(key);
                    readable++;
                }
                catch (Exception ex) when (IsMissingDataProtectionKey(ex))
                {
                    unreadable.Add((key.Id, ex));
                }
            }

            if (unreadable.Count == 0)
            {
                return 0;
            }

            if (readable == 0)
            {
                log.Error(
                    unreadable[0].Error,
                    "None of the {Count} stored IdentityServer signing key(s) ({Kids}) can be read with this data-protection key ring. " +
                    "This usually means this host has the wrong key ring, so no key was deleted: another Identity server may still sign with them. " +
                    "Give this host the right key ring (DataProtectionKeys). If the ring really is lost, delete the keys by hand from the Keys table " +
                    "of the persisted-grant database and restart; everyone must sign in again.",
                    unreadable.Count,
                    string.Join(", ", unreadable.Select(u => u.Id)));
                return 0;
            }

            foreach (var (id, error) in unreadable)
            {
                log.Warning(
                    error,
                    "Deleting IdentityServer signing key {Kid} because its data-protection key is not in the key ring.",
                    id);
                await store.DeleteKeyAsync(id).ConfigureAwait(false);
            }

            var manager = services.GetRequiredService<IKeyManager>();
            await manager.GetCurrentKeysAsync().ConfigureAwait(false);
            log.Warning(
                "Removed {Count} unreadable IdentityServer signing key(s) and loaded a current signing key. Clients that presented a token from a removed key must sign in again.",
                unreadable.Count);
            return unreadable.Count;
        }

        /// <summary>
        /// True when unprotect failed because the ASP.NET data-protection key is absent.
        /// Other failures are left for the caller so a bug cannot wipe the key table.
        /// </summary>
        private static bool IsMissingDataProtectionKey(Exception exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                if (current is CryptographicException)
                {
                    return true;
                }

                if (current is AggregateException aggregate)
                {
                    foreach (var inner in aggregate.InnerExceptions)
                    {
                        if (IsMissingDataProtectionKey(inner))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }
    }
}
