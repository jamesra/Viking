using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Viking.Identity.Data;
using Viking.Identity.Models;
using Viking.Identity.Server.Authorization;

namespace Viking.Identity.Server.Extensions.Services
{
    /// <summary>
    /// Shared minting for viking:// launch codes. Used by WebManagement CreateCode (cookie)
    /// and WebApi POST /api/viking/launch-code (sbfsem-tools bearer).
    /// </summary>
    public class VikingLaunchCodeService
    {
        /// <summary>One-use code lifetime. Returned as expires_in seconds on the API. RFC 6749 4.1.2 recommends at
        /// most 10 minutes for such codes; 10 is James's decision, 2026-12-23 (q002325).</summary>
        public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);

        private readonly ApplicationDbContext _context;
        private readonly IAuthorizationService _authorization;

        public VikingLaunchCodeService(ApplicationDbContext context, IAuthorizationService authorization)
        {
            _context = context;
            _authorization = authorization;
        }

        /// <summary>
        /// Resolves an annotation context by Identity name, numeric id, or endpoint URL.
        /// Name wins over endpoint so AccessibleAnnotationContexts names are unambiguous.
        /// </summary>
        public async Task<AnnotationContext> ResolveVolumeAsync(string volumeKey)
        {
            if (string.IsNullOrWhiteSpace(volumeKey))
                return null;

            var key = volumeKey.Trim();
            var contexts = _context.AnnotationContexts
                .Include(v => v.Parent)
                .Include(v => v.UsersWithPermissions)
                .Include(v => v.GroupsWithPermissions);

            if (long.TryParse(key, out var id))
                return await contexts.FirstOrDefaultAsync(v => v.Id == id);

            return await contexts.FirstOrDefaultAsync(v => v.Name == key)
                ?? await contexts.FirstOrDefaultAsync(v => v.Endpoint != null && v.Endpoint.ToString() == key);
        }

        /// <summary>
        /// Same access rule as the management CreateCode action: site admin, parent OrgUnit admin,
        /// or the Access permission on the annotation context (direct or through a group).
        /// </summary>
        public async Task<bool> UserCanAccessVolumeAsync(AnnotationContext context, ClaimsPrincipal user, string userId)
        {
            if (context == null || string.IsNullOrEmpty(userId))
                return false;

            if (user?.IsInRole(Special.Roles.Admin) == true
                || await _context.GetUsersInAdminRole().AnyAsync(u => u.Id == userId))
                return true;

            if (user != null && await _authorization.IsParentOrgUnitAdminAsync(user, context))
                return true;

            return await _context.UserHasContextAccessAsync(userId, context);
        }

        /// <summary>
        /// Enabled mirror URLs of the context's volume, preferred first. Empty when the context
        /// has no volume yet.
        /// </summary>
        public async Task<List<string>> GetMirrorUrlsAsync(string volumeName)
        {
            if (string.IsNullOrWhiteSpace(volumeName))
                return new List<string>();

            var name = volumeName.Trim();
            var mirrors = await _context.AnnotationContexts
                .Where(v => v.Name == name && v.VolumeId != null)
                .SelectMany(v => v.Volume.Mirrors)
                .Where(m => m.Enabled)
                .OrderBy(m => m.Priority)
                .ThenBy(m => m.Id)
                .Select(m => m.VikingXmlUrl)
                .ToListAsync();

            return mirrors.Where(u => u != null).Select(u => u.ToString()).ToList();
        }

        /// <summary>Persists a one-use code bound to <paramref name="userId"/> and optional annotation context.</summary>
        public async Task<VikingLaunchCode> CreateAsync(string userId, AnnotationContext context)
        {
            ArgumentException.ThrowIfNullOrEmpty(userId);

            var launchCode = new VikingLaunchCode
            {
                Code = Guid.NewGuid().ToString("N"),
                UserId = userId,
                VolumeUrl = context?.Endpoint?.ToString(),
                VolumeName = context?.Name,
                ExpiresAtUtc = DateTime.UtcNow.Add(CodeLifetime)
            };
            _context.VikingLaunchCodes.Add(launchCode);
            await _context.SaveChangesAsync();
            return launchCode;
        }

        /// <summary>
        /// Builds viking://open. <paramref name="location"/> and <paramref name="apiBase"/> are
        /// query-only (not stored). Omit apiBase on the bearer-minted URL; the desktop uses
        /// LaunchExchangeBaseUrl and must not take an exchange host from the link.
        /// <paramref name="contextId"/> is the annotation context the code was minted for, sent as <c>context=</c>:
        /// several contexts share a name (RC1 has three VikingXMLs), and Viking uses the id to find the window that has
        /// exactly that context open. Viking before 1.2.145 ignores it.
        /// </summary>
        public static string BuildOpenUrl(VikingLaunchCode launchCode, string location = null, string apiBase = null, long? contextId = null)
        {
            ArgumentNullException.ThrowIfNull(launchCode);

            var vikingUrl = "viking://open?code=" + Uri.EscapeDataString(launchCode.Code);
            if (contextId > 0)
                vikingUrl += "&context=" + contextId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(launchCode.VolumeUrl))
                vikingUrl += "&volume=" + Uri.EscapeDataString(launchCode.VolumeUrl);
            if (!string.IsNullOrWhiteSpace(launchCode.VolumeName))
                vikingUrl += "&volumeName=" + Uri.EscapeDataString(launchCode.VolumeName);
            if (!string.IsNullOrWhiteSpace(location))
                vikingUrl += "&location=" + Uri.EscapeDataString(location.Trim());
            if (!string.IsNullOrWhiteSpace(apiBase))
                vikingUrl += "&api=" + Uri.EscapeDataString(apiBase.Trim().TrimEnd('/'));
            return vikingUrl;
        }
    }
}
