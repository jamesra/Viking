using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viking.Identity.Data;
using Viking.Identity.Models;

namespace Viking.Identity.Server.Extensions.Services
{
    /// <summary>
    /// Bound from the <c>VolumeRegistration</c> configuration section.
    /// </summary>
    public class VolumeRegistrationOptions
    {
        public const string SectionName = "VolumeRegistration";

        /// <summary>
        /// Ids of existing organizational units that the registration API may add volumes to. Units the API creates
        /// itself are allowed without being listed here (see <see cref="VolumeRegistrationService.RegisteredUnitsGroupName"/>).
        /// Set with <c>VolumeRegistration__AllowedOrganizationalUnitIds__0=12</c>, <c>__1=...</c>.
        /// </summary>
        public long[] AllowedOrganizationalUnitIds { get; set; } = Array.Empty<long>();
    }

    public enum VolumeRegistrationStatus
    {
        /// <summary>A new resource was created.</summary>
        Created,

        /// <summary>The resource already exists where it was asked for; nothing new was created.</summary>
        Existing,

        /// <summary>The request is incomplete or the URL is not an absolute http(s) URL.</summary>
        Invalid,

        /// <summary>The organizational unit does not accept registration from the API.</summary>
        UnitNotAllowed,

        /// <summary>The VikingXML URL is registered under another organizational unit.</summary>
        UrlRegisteredElsewhere,

        /// <summary>The name is taken in a way that is not the same request repeated.</summary>
        NameTaken,

        /// <summary>The VikingXML could not be fetched or parsed; nothing was created.</summary>
        VikingXmlUnavailable,

        /// <summary>The owner's email is not an email address; nothing was created.</summary>
        InvalidOwnerEmail,

        /// <summary>The owner has no account and the invitation email could not be sent; nothing was created.</summary>
        InviteEmailFailed
    }

    /// <summary>
    /// Sends a lab owner's invitation: (email, unit name, invite token). Throws when the email cannot be sent.
    /// </summary>
    public delegate Task SendLabOwnerInvite(string email, string unitName, string inviteToken);

    public class VolumeRegistrationResult
    {
        public VolumeRegistrationStatus Status { get; set; }

        /// <summary>The image set (<see cref="Volume"/>) id; null for a context whose VikingXML was never read.</summary>
        public long? VolumeId { get; set; }

        public long? AnnotationContextId { get; set; }

        public long? OrganizationalUnitId { get; set; }

        /// <summary>
        /// For organizational units: "granted" when the owner holds the unit's Administrator right, "invited" when
        /// the owner has no account and an invitation to register is open.
        /// </summary>
        public string Owner { get; set; }

        /// <summary>When the owner's open invitation expires; set with <see cref="Owner"/> "invited".</summary>
        public DateTime? InviteExpiresUtc { get; set; }

        public string Error { get; set; }

        public bool Created => Status == VolumeRegistrationStatus.Created;
    }

    public class RegisteredVolume
    {
        public long VolumeId { get; set; }
        public string Name { get; set; }

        /// <summary>The highest-priority enabled mirror; null when every mirror is disabled.</summary>
        public Uri VikingXmlUrl { get; set; }
    }

    public class OrganizationalUnitVolumes
    {
        public long OrganizationalUnitId { get; set; }
        public string Name { get; set; }
        public bool Allowed { get; set; }

        /// <summary>The unit's volumes; always empty for a unit that is not allowed.</summary>
        public List<RegisteredVolume> Volumes { get; set; } = new List<RegisteredVolume>();
    }

    /// <summary>
    /// Registers lab units and volumes for machine clients (the NAS capture watcher). A unit is open to the API when
    /// <see cref="VolumeRegistrationOptions"/> lists it or the API created it. Volume creation is the management
    /// site's (<see cref="ResourceProvisioningService.CreateAnnotationContextAsync"/>, then
    /// <see cref="AnnotationServerCatalogSync"/>), except that the VikingXML is read first and nothing is created
    /// when that fails. Unit creation is the collaborator onboarding's (<see cref="CollaboratorOnboardingService"/>).
    /// Both are idempotent: the same request again answers with what exists.
    /// </summary>
    public class VolumeRegistrationService
    {
        /// <summary>
        /// The group whose member resources are the units this API created. Membership grants nothing
        /// (<see cref="ResourceToGroupAssignment"/>); it only records that the API may add volumes to them. An
        /// administrator may add or remove units by hand in the management site. Migration
        /// SiteDefinedDomainExpertsAndAdministratorsGroups renamed it from "Capture watcher units".
        /// </summary>
        public const string RegisteredUnitsGroupName = Special.Groups.RegisteredUnitsName;

        /// <summary>
        /// The group that proof-reads other labs' volumes (James, 2026-12-10). A volume registered, or registered
        /// again, under any unit other than the group's own gives the group read-only access: Access on the context
        /// and Read on its annotation server. Nothing is granted when no group has this name.
        /// </summary>
        public const string ProofreadersGroupName = "Jones Lab Admins";

        /// <summary>Prefix of the watcher's automatic approval marker (e.g. "capture-watcher:auto").</summary>
        public const string AutomaticApprovalPrefix = "capture-watcher:";

        /// <summary>Serializes registrations in this process, so two requests for one name or URL cannot both create it.</summary>
        private static readonly SemaphoreSlim RegistrationLock = new SemaphoreSlim(1, 1);

        private readonly ApplicationDbContext _context;
        private readonly AnnotationServerCatalogSync _catalogSync;
        private readonly ResourceProvisioningService _provisioning;
        private readonly CollaboratorOnboardingService _onboarding;
        private readonly VolumeRegistrationOptions _options;
        private readonly ILogger<VolumeRegistrationService> _logger;

        public VolumeRegistrationService(
            ApplicationDbContext context,
            AnnotationServerCatalogSync catalogSync,
            ResourceProvisioningService provisioning,
            CollaboratorOnboardingService onboarding,
            IOptions<VolumeRegistrationOptions> options,
            ILogger<VolumeRegistrationService> logger = null)
        {
            _context = context;
            _catalogSync = catalogSync;
            _provisioning = provisioning;
            _onboarding = onboarding;
            _options = options?.Value ?? new VolumeRegistrationOptions();
            _logger = logger;
        }

        /// <summary>Ids of the units the API may add volumes to: the configured ones and the ones it created.</summary>
        public async Task<HashSet<long>> AllowedUnitIdsAsync(CancellationToken cancellationToken = default)
        {
            var allowed = new HashSet<long>(_options.AllowedOrganizationalUnitIds ?? Array.Empty<long>());
            var group = await FindRegisteredUnitsGroupAsync(cancellationToken);
            if (group != null)
            {
                allowed.UnionWith(await _context.ResourceToGroupAssignments
                    .Where(a => a.GroupId == group.Id)
                    .Select(a => a.ResourceId)
                    .ToListAsync(cancellationToken));
            }

            return allowed;
        }

        /// <summary>
        /// The annotation context registered for <paramref name="vikingXmlUrl"/> in an allowed unit (as its
        /// endpoint or as a mirror of its volume), or null.
        /// </summary>
        public async Task<VolumeRegistrationResult> FindAsync(Uri vikingXmlUrl, CancellationToken cancellationToken = default)
        {
            var allowed = await AllowedUnitIdsAsync(cancellationToken);
            var match = (await FindContextsAsync(vikingXmlUrl, cancellationToken))
                .FirstOrDefault(c => c.ParentID.HasValue && allowed.Contains(c.ParentID.Value));
            return match == null ? null : Existing(match);
        }

        /// <summary>
        /// Creates a volume in an allowed unit, or answers with the one already registered for the URL there. A new
        /// volume is opened to the unit's owners (users who administer the unit directly), and every registration, new
        /// or repeated, to the proof-readers (<see cref="ProofreadersGroupName"/>).
        /// </summary>
        /// <param name="clientId">OAuth client of the caller, for the log.</param>
        /// <param name="approvedBy">Slack user id of the person who approved the request, for the log. Required.</param>
        public async Task<VolumeRegistrationResult> RegisterAsync(
            long organizationalUnitId,
            string name,
            string description,
            Uri vikingXmlUrl,
            string approvedBy,
            string clientId,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(approvedBy))
                return Fail(VolumeRegistrationStatus.Invalid, "approvedBySlackUserId is required.");

            if (!IsHttpUrl(vikingXmlUrl))
                return Fail(VolumeRegistrationStatus.Invalid, "vikingXmlUrl must be an absolute http or https URL.");

            name = name?.Trim();
            if (string.IsNullOrEmpty(name))
                return Fail(VolumeRegistrationStatus.Invalid, "name is required.");

            if (!(await AllowedUnitIdsAsync(cancellationToken)).Contains(organizationalUnitId)
                || !await _context.OrgUnit.AnyAsync(o => o.Id == organizationalUnitId, cancellationToken))
            {
                return Fail(VolumeRegistrationStatus.UnitNotAllowed,
                    $"Organizational unit {organizationalUnitId} does not accept volume registration.");
            }

            await RegistrationLock.WaitAsync(cancellationToken);
            try
            {
                var matches = await FindContextsAsync(vikingXmlUrl, cancellationToken);
                var mine = matches.FirstOrDefault(c => c.ParentID == organizationalUnitId);
                if (mine != null)
                {
                    // A repeated registration (e.g. a capture appended to the volume) still opens it to the proof-readers.
                    if (await GrantProofreadersReadAsync(mine, cancellationToken))
                    {
                        _logger?.LogInformation(
                            "Volume registration: client {ClientId} repeated volume {Name} (context {ContextId}); read granted to group {Group}. Approved by Slack user {ApprovedBy}.",
                            clientId, mine.Name, mine.Id, ProofreadersGroupName, approvedBy);
                    }
                    return Existing(mine);
                }
                if (matches.Count > 0)
                {
                    return Fail(VolumeRegistrationStatus.UrlRegisteredElsewhere,
                        "This VikingXML URL is registered under another organizational unit.");
                }

                if (_context.IsResourceNameTaken(name, nameof(AnnotationContext)))
                    return Fail(VolumeRegistrationStatus.NameTaken, $"A volume named {name} already exists.");

                // Fetch before creating anything: an unreadable VikingXML leaves no half-registered volume.
                var fetched = await _catalogSync.FetchAsync(vikingXmlUrl, cancellationToken);
                if (fetched.Failure.HasValue)
                    return Fail(VolumeRegistrationStatus.VikingXmlUnavailable, fetched.Error);

                await using var transaction = await BeginTransactionAsync(cancellationToken);

                var created = await _provisioning.CreateAnnotationContextAsync(name, description, organizationalUnitId, vikingXmlUrl);
                var sync = await _catalogSync.ApplyAsync(created, fetched, cancellationToken);
                var owners = await GrantOwnersReadAsync(created, cancellationToken);
                var proofreaders = await GrantProofreadersReadAsync(created, cancellationToken);

                if (transaction != null)
                    await transaction.CommitAsync(cancellationToken);

                _logger?.LogInformation(
                    "Volume registration: client {ClientId} created volume {Name} (context {ContextId}, image set {VolumeId}) " +
                    "in unit {Unit}, approved by Slack user {ApprovedBy}; read granted to {OwnerCount} owner(s){Proofreaders}. {Message}",
                    clientId, created.Name, created.Id, created.VolumeId, organizationalUnitId, approvedBy, owners,
                    proofreaders ? $" and group {ProofreadersGroupName}" : "", sync.Message);

                return new VolumeRegistrationResult
                {
                    Status = VolumeRegistrationStatus.Created,
                    AnnotationContextId = created.Id,
                    VolumeId = created.VolumeId,
                    OrganizationalUnitId = organizationalUnitId
                };
            }
            finally
            {
                RegistrationLock.Release();
            }
        }

        /// <summary>
        /// Creates a top-level lab unit with <paramref name="ownerEmail"/>'s user as its administrator, or, when a
        /// unit with exactly this name exists and is open to the API, answers with it and grants the owner again if
        /// the grant is missing. An owner with no account is invited (James, q001361): <paramref name="sendInvite"/>
        /// emails them a registration link, and they administer the unit once they register. The email goes out
        /// before anything is written, so a failed send creates nothing; a repeated request with an open invitation
        /// sends no second email.
        /// </summary>
        public async Task<VolumeRegistrationResult> CreateOrganizationalUnitAsync(
            string name,
            string ownerEmail,
            string approvedBy,
            string clientId,
            SendLabOwnerInvite sendInvite,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(approvedBy))
                return Fail(VolumeRegistrationStatus.Invalid, "approvedBySlackUserId is required.");

            // The watcher marks its own unattended volume creates "capture-watcher:auto"; a new lab always needs a
            // person's approval, so an automatic marker is refused here.
            if (approvedBy.Trim().StartsWith(AutomaticApprovalPrefix, StringComparison.OrdinalIgnoreCase))
                return Fail(VolumeRegistrationStatus.Invalid,
                    "A new organizational unit needs a person's approval; automatic approvals are refused.");

            name = name?.Trim();
            if (string.IsNullOrEmpty(name))
                return Fail(VolumeRegistrationStatus.Invalid, "name is required.");

            if (string.IsNullOrWhiteSpace(ownerEmail))
                return Fail(VolumeRegistrationStatus.Invalid, "ownerEmail is required.");

            ownerEmail = ownerEmail.Trim();
            if (!IsEmailAddress(ownerEmail))
                return Fail(VolumeRegistrationStatus.InvalidOwnerEmail, "invalid_owner_email");

            await RegistrationLock.WaitAsync(cancellationToken);
            try
            {
                // The name check runs first, so a repeated request for a unit whose owner is unknown still says 409
                // when the name belongs to someone else.
                var sameName = await _context.OrgUnit
                    .Where(o => o.Name == name)
                    .ToListAsync(cancellationToken);
                var existing = sameName.Where(o => string.Equals(o.Name, name, StringComparison.Ordinal)).OrderBy(o => o.Id).ToList();
                var allowed = await AllowedUnitIdsAsync(cancellationToken);

                if (sameName.Count > 0 && (existing.Count != 1 || !allowed.Contains(existing[0].Id)))
                {
                    return Fail(VolumeRegistrationStatus.NameTaken,
                        $"An organizational unit named {name} exists and is not one this client may manage.");
                }

                var owner = await _onboarding.FindOwnerAsync(ownerEmail);
                if (owner == null)
                    return await InviteOwnerAsync(existing.SingleOrDefault(), name, ownerEmail, approvedBy, clientId, sendInvite, cancellationToken);

                if (existing.Count == 1)
                {
                    var unit = existing[0];
                    await _onboarding.GrantLabOwnerAsync(owner.Id, unit.Id);
                    _logger?.LogInformation(
                        "Unit registration: client {ClientId} repeated unit {Name} ({UnitId}); owner {OwnerId} holds Administrator. Approved by Slack user {ApprovedBy}.",
                        clientId, unit.Name, unit.Id, owner.Id, approvedBy);
                    return new VolumeRegistrationResult
                    {
                        Status = VolumeRegistrationStatus.Existing,
                        OrganizationalUnitId = unit.Id,
                        Owner = "granted"
                    };
                }

                await using var transaction = await BeginTransactionAsync(cancellationToken);

                var created = await _onboarding.CreateLabAsync(name, null, null);
                await _onboarding.GrantLabOwnerAsync(owner.Id, created.Id);
                var group = await EnsureRegisteredUnitsGroupAsync(cancellationToken);
                _context.ResourceToGroupAssignments.Add(new ResourceToGroupAssignment { GroupId = group.Id, ResourceId = created.Id });
                await _context.SaveChangesAsync(cancellationToken);

                if (transaction != null)
                    await transaction.CommitAsync(cancellationToken);

                _logger?.LogInformation(
                    "Unit registration: client {ClientId} created unit {Name} ({UnitId}) with owner {OwnerId}, approved by Slack user {ApprovedBy}.",
                    clientId, created.Name, created.Id, owner.Id, approvedBy);

                return new VolumeRegistrationResult
                {
                    Status = VolumeRegistrationStatus.Created,
                    OrganizationalUnitId = created.Id,
                    Owner = "granted"
                };
            }
            finally
            {
                RegistrationLock.Release();
            }
        }

        /// <summary>
        /// The unknown-owner branch of <see cref="CreateOrganizationalUnitAsync"/>, under the registration lock:
        /// answers with an open invitation, or emails a new one and then creates the unit (when
        /// <paramref name="unit"/> is null) and the invitation.
        /// </summary>
        private async Task<VolumeRegistrationResult> InviteOwnerAsync(
            OrganizationalUnit unit,
            string name,
            string ownerEmail,
            string approvedBy,
            string clientId,
            SendLabOwnerInvite sendInvite,
            CancellationToken cancellationToken)
        {
            if (unit != null)
            {
                var open = await _onboarding.FindOpenUnitInviteAsync(unit.Id, ownerEmail);
                if (open != null)
                    return Invited(VolumeRegistrationStatus.Existing, unit.Id, open.ExpiresAtUtc);
            }

            if (sendInvite == null)
                return Fail(VolumeRegistrationStatus.InviteEmailFailed, "invite_email_failed");

            // Send first: when the email fails, nothing has been written.
            var token = Guid.NewGuid().ToString("N");
            try
            {
                await sendInvite(ownerEmail, name, token);
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Unit registration: client {ClientId} could not email the invitation for unit {Name}.", clientId, name);
                return Fail(VolumeRegistrationStatus.InviteEmailFailed, "invite_email_failed");
            }

            await using var transaction = await BeginTransactionAsync(cancellationToken);

            var status = VolumeRegistrationStatus.Existing;
            if (unit == null)
            {
                unit = await _onboarding.CreateLabAsync(name, null, null);
                var group = await EnsureRegisteredUnitsGroupAsync(cancellationToken);
                _context.ResourceToGroupAssignments.Add(new ResourceToGroupAssignment { GroupId = group.Id, ResourceId = unit.Id });
                status = VolumeRegistrationStatus.Created;
            }

            var invite = _onboarding.AddUnitInvite(token, unit.Id, ownerEmail, clientId ?? VikingOAuthClients.CaptureWatcher);
            await _context.SaveChangesAsync(cancellationToken);

            if (transaction != null)
                await transaction.CommitAsync(cancellationToken);

            _logger?.LogInformation(
                "Unit registration: client {ClientId} {Action} unit {Name} ({UnitId}); its owner has no account and was emailed an invitation, approved by Slack user {ApprovedBy}.",
                clientId, status == VolumeRegistrationStatus.Created ? "created" : "repeated", unit.Name, unit.Id, approvedBy);

            return Invited(status, unit.Id, invite.ExpiresAtUtc);
        }

        private static VolumeRegistrationResult Invited(VolumeRegistrationStatus status, long unitId, DateTime expiresUtc) =>
            new VolumeRegistrationResult
            {
                Status = status,
                OrganizationalUnitId = unitId,
                Owner = "invited",
                InviteExpiresUtc = expiresUtc
            };

        private static bool IsEmailAddress(string value) =>
            System.Net.Mail.MailAddress.TryCreate(value, out var address)
            && string.Equals(address.Address, value, StringComparison.OrdinalIgnoreCase)
            && address.Host.Contains('.');

        /// <summary>
        /// Every organizational unit, with the volumes of the allowed ones. Read-only.
        /// </summary>
        public async Task<List<OrganizationalUnitVolumes>> ListOrganizationalUnitsAsync(CancellationToken cancellationToken = default)
        {
            var units = await _context.OrgUnit.AsNoTracking().ToListAsync(cancellationToken);
            var allowed = await AllowedUnitIdsAsync(cancellationToken);
            var allowedIds = units.Select(u => u.Id).Where(allowed.Contains).ToList();

            var contexts = await _context.AnnotationContexts.AsNoTracking()
                .Include(c => c.Volume).ThenInclude(v => v.Mirrors)
                .Where(c => c.ParentID.HasValue && allowedIds.Contains(c.ParentID.Value) && c.VolumeId != null)
                .ToListAsync(cancellationToken);

            return units.ByName().Select(u => new OrganizationalUnitVolumes
            {
                OrganizationalUnitId = u.Id,
                Name = u.Name,
                Allowed = allowed.Contains(u.Id),
                Volumes = contexts
                    .Where(c => c.ParentID == u.Id)
                    .Select(c => c.Volume)
                    .GroupBy(v => v.Id)
                    .Select(g => g.First())
                    .ByName(v => v.Name)
                    .Select(v => new RegisteredVolume
                    {
                        VolumeId = v.Id,
                        Name = v.Name,
                        VikingXmlUrl = AnnotationServerCatalogSync.PrimaryMirror(v)?.VikingXmlUrl
                    })
                    .ToList()
            }).ToList();
        }

        /// <summary>
        /// Gives every user who administers the context's unit directly (site administrators excepted: they see
        /// everything) Access on the context and Read on its annotation server, so they can open the new volume.
        /// Administering a unit alone does not open its volumes in Viking. Returns how many users were granted.
        /// </summary>
        private async Task<int> GrantOwnersReadAsync(AnnotationContext created, CancellationToken cancellationToken)
        {
            if (!created.ParentID.HasValue)
                return 0;

            var adminRoleUserIds = await _context.GetUsersInAdminRole().Select(u => u.Id).ToListAsync(cancellationToken);
            var ownerIds = await _context.GrantedUserPermissions
                .Where(p => p.ResourceId == created.ParentID.Value && p.PermissionId == OrgUnitPermission.Admin.Id())
                .Select(p => p.UserId)
                .Distinct()
                .ToListAsync(cancellationToken);
            ownerIds = ownerIds.Except(adminRoleUserIds).ToList();

            foreach (var ownerId in ownerIds)
            {
                await _provisioning.GrantUserPermissionsAsync(ownerId, created.Id, new[] { AnnotationContextPermission.Access.Id() });
                if (created.AnnotationServerId.HasValue)
                {
                    await _provisioning.GrantUserPermissionsAsync(ownerId, created.AnnotationServerId.Value,
                        new[] { AnnotationServerPermission.Read.Id() });
                }
            }

            return ownerIds.Count;
        }

        /// <summary>
        /// Gives <see cref="ProofreadersGroupName"/> Access on the context and Read on its annotation server, unless the
        /// context belongs to the group's own unit. Returns true when a grant was added.
        /// </summary>
        private async Task<bool> GrantProofreadersReadAsync(AnnotationContext context, CancellationToken cancellationToken)
        {
            var group = await _context.Group.AsNoTracking()
                .Where(g => g.Name == ProofreadersGroupName)
                .OrderBy(g => g.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (group == null || context.ParentID == group.ParentID)
                return false;

            var grants = new List<(long ResourceId, string PermissionId)> { (context.Id, AnnotationContextPermission.Access.Id()) };
            if (context.AnnotationServerId.HasValue)
                grants.Add((context.AnnotationServerId.Value, AnnotationServerPermission.Read.Id()));

            var added = false;
            foreach (var (resourceId, permissionId) in grants)
            {
                if (await _context.GrantedGroupPermissions.AnyAsync(
                        p => p.ResourceId == resourceId && p.GroupId == group.Id && p.PermissionId == permissionId, cancellationToken))
                    continue;

                _context.GrantedGroupPermissions.Add(new GrantedGroupPermission
                {
                    ResourceId = resourceId,
                    GroupId = group.Id,
                    PermissionId = permissionId
                });
                added = true;
            }

            if (added)
                await _context.SaveChangesAsync(cancellationToken);
            return added;
        }

        private Task<Group> FindRegisteredUnitsGroupAsync(CancellationToken cancellationToken) =>
            _context.Group
                .Where(g => g.Name == RegisteredUnitsGroupName && g.ParentID == null)
                .OrderBy(g => g.Id)
                .FirstOrDefaultAsync(cancellationToken);

        private async Task<Group> EnsureRegisteredUnitsGroupAsync(CancellationToken cancellationToken)
        {
            var group = await FindRegisteredUnitsGroupAsync(cancellationToken);
            if (group != null)
                return group;

            group = new Group
            {
                Name = RegisteredUnitsGroupName,
                Description = "Organizational units created by the capture-watcher client; it may add volumes to them. Membership grants no rights.",
                ResourceTypeId = nameof(Group)
            };
            _context.Group.Add(group);
            await _context.SaveChangesAsync(cancellationToken);
            return group;
        }

        /// <summary>A transaction on SQL Server; null on the in-memory provider (tests), which has none.</summary>
        private async Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
            _context.Database.IsRelational()
                ? await _context.Database.BeginTransactionAsync(cancellationToken)
                : null;

        /// <summary>Contexts whose endpoint, or a mirror of whose volume, is <paramref name="vikingXmlUrl"/>; lowest Id first.</summary>
        private async Task<List<AnnotationContext>> FindContextsAsync(Uri vikingXmlUrl, CancellationToken cancellationToken)
        {
            if (!IsHttpUrl(vikingXmlUrl))
                return new List<AnnotationContext>();

            // Compared in memory: SameUrl ignores case, which a database collation may or may not do. The tables are small.
            var mirrorVolumeIds = (await _context.VolumeMirrors.AsNoTracking()
                    .Select(m => new { m.VolumeId, m.VikingXmlUrl })
                    .ToListAsync(cancellationToken))
                .Where(m => AnnotationServerCatalogSync.SameUrl(m.VikingXmlUrl, vikingXmlUrl))
                .Select(m => m.VolumeId)
                .ToHashSet();

            return (await _context.AnnotationContexts.AsNoTracking().ToListAsync(cancellationToken))
                .Where(c => AnnotationServerCatalogSync.SameUrl(c.Endpoint, vikingXmlUrl)
                    || (c.VolumeId.HasValue && mirrorVolumeIds.Contains(c.VolumeId.Value)))
                .OrderBy(c => c.Id)
                .ToList();
        }

        private static VolumeRegistrationResult Existing(AnnotationContext context) => new VolumeRegistrationResult
        {
            Status = VolumeRegistrationStatus.Existing,
            AnnotationContextId = context.Id,
            VolumeId = context.VolumeId,
            OrganizationalUnitId = context.ParentID
        };

        private static VolumeRegistrationResult Fail(VolumeRegistrationStatus status, string error) =>
            new VolumeRegistrationResult { Status = status, Error = error };

        private static bool IsHttpUrl(Uri url) =>
            url != null && url.IsAbsoluteUri && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps);
    }
}
