using System;
using System.Linq;
using System.Threading.Tasks;
using Duende.IdentityServer.EntityFramework.DbContexts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Viking.Identity.Server.Extensions.Services
{
    /// <summary>
    /// Signs a user out of every app after an emailed password reset or an administrator's password set, by deleting
    /// the user's persisted grants (refresh tokens, reference access tokens, consents) from the Identity server's
    /// operational store. Without this a lost device keeps API access until its refresh token expires (Duende's
    /// default: 30 days), because the server's profile check only asks whether the user exists.
    /// </summary>
    /// <remarks>
    /// A password change the user makes themselves does not revoke (James, review q001105, 2026-12-07).
    /// Revocation failing never undoes or fails the password change: it is logged as an error.
    /// </remarks>
    public class UserTokenRevocation
    {
        readonly PersistedGrantDbContext _grants;
        readonly ILogger<UserTokenRevocation> _logger;

        public UserTokenRevocation(PersistedGrantDbContext grants, ILogger<UserTokenRevocation> logger)
        {
            _grants = grants;
            _logger = logger;
        }

        /// <summary>Deletes every persisted grant of <paramref name="subjectId"/> (the user's Id).</summary>
        /// <returns>The number of grants deleted, or -1 when the store could not be reached.</returns>
        public async Task<int> RevokeAllAsync(string subjectId, string reason)
        {
            try
            {
                var grants = await _grants.PersistedGrants.Where(g => g.SubjectId == subjectId).ToListAsync();
                _grants.PersistedGrants.RemoveRange(grants);
                await _grants.SaveChangesAsync();
                _logger.LogInformation("Revoked {Count} grants of user {SubjectId} after {Reason}.",
                    grants.Count, subjectId, reason);
                return grants.Count;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not revoke the grants of user {SubjectId} after {Reason}; their " +
                                     "refresh tokens stay valid until they expire.", subjectId, reason);
                return -1;
            }
        }
    }
}
