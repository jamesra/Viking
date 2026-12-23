using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Viking.Identity.Data;
using Viking.Identity.Models;

namespace Viking.Identity.Server.Extensions.Services
{
    public class CollaboratorOnboardingResult
    {
        public long OrganizationalUnitId { get; set; }
        public string OrganizationalUnitName { get; set; }
        public long AnnotationContextId { get; set; }
        public string AnnotationContextName { get; set; }
        public string InviteToken { get; set; }
        public bool ExistingUserGranted { get; set; }
        public string CollaboratorEmail { get; set; }
    }

    public class CollaboratorInviteInfo
    {
        public string Token { get; set; }
        public string Email { get; set; }
        public string OrganizationalUnitName { get; set; }
        public string AnnotationContextName { get; set; }
        public bool IsValid { get; set; }
        public string ErrorMessage { get; set; }

        /// <summary>What the registration page tells the invitee they are joining.</summary>
        public string JoiningMessage => string.IsNullOrEmpty(AnnotationContextName)
            ? $"You are joining organization {OrganizationalUnitName} as its administrator."
            : $"You are joining organization {OrganizationalUnitName} for volume {AnnotationContextName}.";
    }

    /// <summary>
    /// Orchestrates lab org + volume creation and collaborator invite lifecycle.
    /// Delegates persistence to <see cref="ResourceProvisioningService"/>.
    /// </summary>
    public class CollaboratorOnboardingService
    {
        /// <summary>How long an invitation link works. James's decision, 2026-12-22 (q002315): no standard sets a number.</summary>
        public static readonly TimeSpan DefaultInviteLifetime = TimeSpan.FromDays(14);

        private readonly ApplicationDbContext _context;
        private readonly ResourceProvisioningService _provisioning;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly AnnotationServerCatalogSync _catalogSync;

        /// <param name="catalogSync">Links the new volume to its annotation server so the collaborator's
        /// grants land there. Without it grants go on the volume.</param>
        public CollaboratorOnboardingService(
            ApplicationDbContext context,
            ResourceProvisioningService provisioning,
            UserManager<ApplicationUser> userManager,
            AnnotationServerCatalogSync catalogSync = null)
        {
            _context = context;
            _provisioning = provisioning;
            _userManager = userManager;
            _catalogSync = catalogSync;
        }

        public async Task<CollaboratorOnboardingResult> CreateLabAndInviteAsync(
            string orgName,
            string orgDescription,
            long? parentOrgId,
            string volumeName,
            string volumeDescription,
            Uri vikingXmlUrl,
            string collaboratorEmail,
            string createdByUserId)
        {
            if (string.IsNullOrWhiteSpace(collaboratorEmail))
                throw new ArgumentException("Collaborator email is required.", nameof(collaboratorEmail));

            if (_context.IsResourceNameTaken(orgName, nameof(OrganizationalUnit)))
                throw new InvalidOperationException($"An organizational unit named {orgName} already exists.");

            if (_context.IsResourceNameTaken(volumeName, nameof(AnnotationContext)))
                throw new InvalidOperationException($"A volume named {volumeName} already exists.");

            // Network fetch happens before the transaction so no database locks are held while it runs.
            var catalog = _catalogSync == null ? null : await _catalogSync.FetchAsync(vikingXmlUrl);

            if (_context.Database.IsRelational())
            {
                await using var transaction = await _context.Database.BeginTransactionAsync();
                try
                {
                    var result = await CreateLabAndInviteCoreAsync(
                        orgName, orgDescription, parentOrgId, volumeName, volumeDescription,
                        vikingXmlUrl, collaboratorEmail, createdByUserId, catalog);
                    await transaction.CommitAsync();
                    return result;
                }
                catch
                {
                    await transaction.RollbackAsync();
                    throw;
                }
            }

            return await CreateLabAndInviteCoreAsync(
                orgName, orgDescription, parentOrgId, volumeName, volumeDescription,
                vikingXmlUrl, collaboratorEmail, createdByUserId, catalog);
        }

        private async Task<CollaboratorOnboardingResult> CreateLabAndInviteCoreAsync(
            string orgName,
            string orgDescription,
            long? parentOrgId,
            string volumeName,
            string volumeDescription,
            Uri vikingXmlUrl,
            string collaboratorEmail,
            string createdByUserId,
            VikingXmlFetchResult catalog)
        {
            var org = await CreateLabAsync(orgName, orgDescription, parentOrgId);

            var volume = await _provisioning.CreateAnnotationContextAsync(volumeName, volumeDescription, org.Id, vikingXmlUrl);
            if (catalog != null)
                await _catalogSync.ApplyAsync(volume, catalog);

            var result = new CollaboratorOnboardingResult
            {
                OrganizationalUnitId = org.Id,
                OrganizationalUnitName = org.Name,
                AnnotationContextId = volume.Id,
                AnnotationContextName = volume.Name,
                CollaboratorEmail = collaboratorEmail.Trim()
            };

            var existingUser = await FindOwnerAsync(result.CollaboratorEmail);
            if (existingUser != null)
            {
                await GrantLabOwnerAsync(existingUser.Id, org.Id);
                await _provisioning.GrantUserAnnotationContextFullAccessAsync(existingUser.Id, volume.Id);
                result.ExistingUserGranted = true;
                return result;
            }

            var now = DateTime.UtcNow;
            var invite = new CollaboratorInvite
            {
                Token = Guid.NewGuid().ToString("N"),
                Email = result.CollaboratorEmail,
                OrganizationalUnitId = org.Id,
                AnnotationContextId = volume.Id,
                CreatedByUserId = createdByUserId,
                CreatedAtUtc = now,
                ExpiresAtUtc = now.Add(DefaultInviteLifetime)
            };

            _context.CollaboratorInvites.Add(invite);
            await _context.SaveChangesAsync();

            result.InviteToken = invite.Token;
            return result;
        }

        /// <summary>
        /// Creates a lab's organizational unit and makes every site administrator its administrator. Does not check
        /// the name; callers do.
        /// </summary>
        public async Task<OrganizationalUnit> CreateLabAsync(string orgName, string orgDescription, long? parentOrgId)
        {
            var org = await _provisioning.CreateOrganizationalUnitAsync(orgName, orgDescription, parentOrgId);
            await _provisioning.GrantSiteAdminsOrgUnitAdminAsync(org.Id);
            return org;
        }

        /// <summary>The registered user with <paramref name="email"/>, or null.</summary>
        public Task<ApplicationUser> FindOwnerAsync(string email) =>
            string.IsNullOrWhiteSpace(email) ? Task.FromResult<ApplicationUser>(null) : _userManager.FindByEmailAsync(email.Trim());

        /// <summary>Makes the user an administrator of the lab's unit; does nothing when they already are.</summary>
        public Task GrantLabOwnerAsync(string userId, long orgId) => _provisioning.GrantUserOrgUnitAdminAsync(userId, orgId);

        public async Task<CollaboratorInviteInfo> GetInviteInfoAsync(string token)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return new CollaboratorInviteInfo
                {
                    IsValid = false,
                    ErrorMessage = "Invite token is missing."
                };
            }

            var invite = await _context.CollaboratorInvites
                .Include(i => i.OrganizationalUnit)
                .Include(i => i.AnnotationContext)
                .FirstOrDefaultAsync(i => i.Token == token);

            if (invite == null)
            {
                return new CollaboratorInviteInfo
                {
                    IsValid = false,
                    ErrorMessage = "Invite was not found."
                };
            }

            if (invite.ClaimedAtUtc.HasValue)
            {
                return new CollaboratorInviteInfo
                {
                    Token = token,
                    Email = invite.Email,
                    IsValid = false,
                    ErrorMessage = "Invite has already been used."
                };
            }

            if (invite.ExpiresAtUtc < DateTime.UtcNow)
            {
                return new CollaboratorInviteInfo
                {
                    Token = token,
                    Email = invite.Email,
                    IsValid = false,
                    ErrorMessage = "Invite has expired."
                };
            }

            return new CollaboratorInviteInfo
            {
                Token = invite.Token,
                Email = invite.Email,
                OrganizationalUnitName = invite.OrganizationalUnit?.Name,
                AnnotationContextName = invite.AnnotationContext?.Name,
                IsValid = true
            };
        }

        public async Task RedeemInviteAsync(string token, string userId, string userEmail)
        {
            if (string.IsNullOrWhiteSpace(token))
                throw new ArgumentException("Invite token is required.", nameof(token));

            if (_context.Database.IsRelational())
            {
                await using var transaction = await _context.Database.BeginTransactionAsync();
                try
                {
                    await RedeemInviteCoreAsync(token, userId, userEmail);
                    await transaction.CommitAsync();
                }
                catch
                {
                    await transaction.RollbackAsync();
                    throw;
                }
                return;
            }

            await RedeemInviteCoreAsync(token, userId, userEmail);
        }

        private async Task RedeemInviteCoreAsync(string token, string userId, string userEmail)
        {
            var invite = await _context.CollaboratorInvites
                .FirstOrDefaultAsync(i => i.Token == token);

            if (invite == null)
                throw new InvalidOperationException("Invite was not found.");

            if (invite.ClaimedAtUtc.HasValue)
                throw new InvalidOperationException("Invite has already been used.");

            if (invite.ExpiresAtUtc < DateTime.UtcNow)
                throw new InvalidOperationException("Invite has expired.");

            if (!string.Equals(invite.Email, userEmail?.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Registration email does not match the invite.");

            // Claim first so concurrent redeem attempts fail before grants.
            invite.ClaimedAtUtc = DateTime.UtcNow;
            invite.ClaimedByUserId = userId;
            await _context.SaveChangesAsync();

            await _provisioning.GrantUserOrgUnitAdminAsync(userId, invite.OrganizationalUnitId);
            if (invite.AnnotationContextId.HasValue)
                await _provisioning.GrantUserAnnotationContextFullAccessAsync(userId, invite.AnnotationContextId.Value);
            else
                await GrantUnitVolumesReadAsync(userId, invite.OrganizationalUnitId);
        }

        /// <summary>
        /// Access on every volume directly in the unit and Read on its annotation server: what an owner gets when a
        /// volume is registered (<see cref="VolumeRegistrationService"/>), for volumes registered before they joined.
        /// </summary>
        private async Task GrantUnitVolumesReadAsync(string userId, long organizationalUnitId)
        {
            var contexts = await _context.AnnotationContexts
                .Where(c => c.ParentID == organizationalUnitId)
                .Select(c => new { c.Id, c.AnnotationServerId })
                .ToListAsync();

            foreach (var context in contexts)
            {
                await _provisioning.GrantUserPermissionsAsync(userId, context.Id, new[] { AnnotationContextPermission.Access.Id() });
                if (context.AnnotationServerId.HasValue)
                {
                    await _provisioning.GrantUserPermissionsAsync(userId, context.AnnotationServerId.Value,
                        new[] { AnnotationServerPermission.Read.Id() });
                }
            }
        }

        /// <summary>
        /// The unclaimed, unexpired unit-only invite for <paramref name="email"/> to <paramref name="organizationalUnitId"/>,
        /// or null.
        /// </summary>
        public Task<CollaboratorInvite> FindOpenUnitInviteAsync(long organizationalUnitId, string email)
        {
            var now = DateTime.UtcNow;
            var normalized = email.Trim();
            return _context.CollaboratorInvites
                .Where(i => i.OrganizationalUnitId == organizationalUnitId && i.AnnotationContextId == null
                    && i.ClaimedAtUtc == null && i.ExpiresAtUtc > now && i.Email == normalized)
                .OrderByDescending(i => i.ExpiresAtUtc)
                .FirstOrDefaultAsync();
        }

        /// <summary>
        /// Adds a unit-only invite: when <paramref name="email"/> registers with it they administer the unit and can
        /// read its volumes. The caller sends the registration link carrying <paramref name="token"/>, and saves.
        /// </summary>
        public CollaboratorInvite AddUnitInvite(string token, long organizationalUnitId, string email, string createdBy)
        {
            var now = DateTime.UtcNow;
            var invite = new CollaboratorInvite
            {
                Token = token,
                Email = email.Trim(),
                OrganizationalUnitId = organizationalUnitId,
                AnnotationContextId = null,
                CreatedByUserId = createdBy,
                CreatedAtUtc = now,
                ExpiresAtUtc = now.Add(DefaultInviteLifetime)
            };
            _context.CollaboratorInvites.Add(invite);
            return invite;
        }

        /// <summary>
        /// Removes invites that reference an organizational unit or any of its child volumes.
        /// Call before deleting the org to satisfy Restrict FKs.
        /// </summary>
        public async Task DeleteInvitesForOrganizationalUnitAsync(long organizationalUnitId)
        {
            var childVolumeIds = await _context.AnnotationContexts
                .Where(v => v.ParentID == organizationalUnitId)
                .Select(v => v.Id)
                .ToListAsync();

            var invites = await _context.CollaboratorInvites
                .Where(i => i.OrganizationalUnitId == organizationalUnitId
                    || (i.AnnotationContextId.HasValue && childVolumeIds.Contains(i.AnnotationContextId.Value)))
                .ToListAsync();

            if (invites.Count == 0)
                return;

            _context.CollaboratorInvites.RemoveRange(invites);
            await _context.SaveChangesAsync();
        }

        /// <summary>
        /// Removes invites that reference a volume. Call before deleting the volume.
        /// </summary>
        public async Task DeleteInvitesForAnnotationContextAsync(long volumeId)
        {
            var invites = await _context.CollaboratorInvites
                .Where(i => i.AnnotationContextId == volumeId)
                .ToListAsync();

            if (invites.Count == 0)
                return;

            _context.CollaboratorInvites.RemoveRange(invites);
            await _context.SaveChangesAsync();
        }
    }
}
