using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Viking.Identity.Data;
using Viking.Identity.Models;
using Viking.Identity.Server;
using Viking.Identity.Server.Extensions.Services;
using Xunit;

namespace TestIdentityModel
{
    /// <summary>
    /// The capture watcher's registration API (POST/GET /api/volumes, GET/POST /api/organizationalUnits) at the
    /// service level, on the in-memory provider. <see cref="VolumeRegistrationSqlTests"/> runs the create paths on
    /// SQL Server, where they use transactions.
    /// </summary>
    public class VolumeRegistrationTests
    {
        internal const string Url = "https://images.example/NewVol/Volume.VikingXML";
        internal const string ApprovedBy = "U0TEST";
        internal const string ClientId = VikingOAuthClients.CaptureWatcher;

        internal sealed class Harness
        {
            public ApplicationDbContext Db;
            public FakeXmlSource Xml = new FakeXmlSource();
            public VolumeRegistrationOptions Options = new VolumeRegistrationOptions();
            public long LabId;
            public long OtherLabId;
            public string OwnerId;
            public string OwnerEmail;
            public string SiteAdminId;

            /// <summary>Invitations "emailed" so far: (email, unit name, token).</summary>
            public System.Collections.Generic.List<(string Email, string Unit, string Token)> SentInvites = new();

            /// <summary>When true, sending an invitation throws, as a failed SMTP send does.</summary>
            public bool FailInviteEmail;

            public Task SendInvite(string email, string unit, string token)
            {
                if (FailInviteEmail)
                    throw new InvalidOperationException("SMTP is down");
                SentInvites.Add((email, unit, token));
                return Task.CompletedTask;
            }

            public VolumeRegistrationService Service()
            {
                var provisioning = new ResourceProvisioningService(Db);
                var catalog = new AnnotationServerCatalogSync(Db, Xml);
                var onboarding = new CollaboratorOnboardingService(Db, provisioning, CreateUserManager(Db), catalog);
                return new VolumeRegistrationService(Db, catalog, provisioning, onboarding,
                    Microsoft.Extensions.Options.Options.Create(Options));
            }
        }

        /// <summary>Two labs; Lab is allowed and has a registered owner, Other is not allowed.</summary>
        internal static async Task<Harness> SeedAsync(ApplicationDbContext db)
        {
            var unique = Guid.NewGuid().ToString("N").Substring(0, 8);
            var h = new Harness { Db = db };
            var provisioning = new ResourceProvisioningService(db);

            h.SiteAdminId = db.CreateUser($"admin-{unique}", "AdminPass1!", $"admin-{unique}@example.com");
            db.UserRoles.Add(new IdentityUserRole<string> { UserId = h.SiteAdminId, RoleId = Special.Roles.AdminId });
            h.OwnerEmail = $"owner-{unique}@example.com";
            h.OwnerId = db.CreateUser($"owner-{unique}", "OwnerPass1!", h.OwnerEmail);
            await db.SaveChangesAsync();

            h.LabId = (await provisioning.CreateOrganizationalUnitAsync($"Lab-{unique}", null, null)).Id;
            h.OtherLabId = (await provisioning.CreateOrganizationalUnitAsync($"Other-{unique}", null, null)).Id;
            await provisioning.GrantUserOrgUnitAdminAsync(h.OwnerId, h.LabId);
            await provisioning.GrantSiteAdminsOrgUnitAdminAsync(h.LabId);

            h.Options.AllowedOrganizationalUnitIds = new[] { h.LabId };
            h.Xml[Url] = CatalogXml.WithEndpoint("NewVol", "https://images.example/NewVol", $"https://webann.example/NewVol{unique}/");
            return h;
        }

        internal static UserManager<ApplicationUser> CreateUserManager(ApplicationDbContext context) =>
            new UserManager<ApplicationUser>(
                new UserStore<ApplicationUser>(context),
                Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
                new PasswordHasher<ApplicationUser>(),
                Array.Empty<IUserValidator<ApplicationUser>>(),
                Array.Empty<IPasswordValidator<ApplicationUser>>(),
                new UpperInvariantLookupNormalizer(),
                new IdentityErrorDescriber(),
                null,
                null);

        private static Task<VolumeRegistrationResult> Register(Harness h, long unitId, string name = "NewVol", string url = Url, string approvedBy = ApprovedBy) =>
            h.Service().RegisterAsync(unitId, name, "captured", new Uri(url), approvedBy, ClientId);

        [Fact]
        public async Task Register_CreatesContextAndVolume_AfterReadingTheVikingXml()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);

            var result = await Register(h, h.LabId);

            Assert.Equal(VolumeRegistrationStatus.Created, result.Status);
            Assert.True(result.Created);
            var context = await db.AnnotationContexts.Include(c => c.Volume).ThenInclude(v => v.Mirrors)
                .SingleAsync(c => c.Id == result.AnnotationContextId);
            Assert.Equal(h.LabId, context.ParentID);
            Assert.Equal(new Uri(Url), context.Endpoint);
            Assert.Equal(context.VolumeId, result.VolumeId);
            Assert.Equal(new Uri(Url), Assert.Single(context.Volume.Mirrors).VikingXmlUrl);
            Assert.NotNull(context.AnnotationServerId);
        }

        [Fact]
        public async Task Register_GrantsTheUnitOwnerAccessAndRead_NotSiteAdmins()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);

            var result = await Register(h, h.LabId);
            var context = await db.AnnotationContexts.SingleAsync(c => c.Id == result.AnnotationContextId);

            Assert.True(await db.IsUserPermitted(context.Id, h.OwnerId, AnnotationContextPermission.Access.Id()));
            Assert.True(await db.GrantedUserPermissions.AnyAsync(p =>
                p.UserId == h.OwnerId && p.ResourceId == context.AnnotationServerId && p.PermissionId == AnnotationServerPermission.Read.Id()));
            Assert.False(await db.GrantedUserPermissions.AnyAsync(p =>
                p.UserId == h.OwnerId && p.ResourceId == context.AnnotationServerId && p.PermissionId == AnnotationServerPermission.Annotate.Id()));
            Assert.False(await db.GrantedUserPermissions.AnyAsync(p => p.UserId == h.SiteAdminId && p.ResourceId == context.Id));
        }

        /// <summary>Adds the proof-readers group under <paramref name="parentUnitId"/>, as "Jones Lab Admins" sits under Jones Lab.</summary>
        private static async Task<long> AddProofreadersAsync(ApplicationDbContext db, long parentUnitId)
        {
            var group = new Group
            {
                Name = VolumeRegistrationService.ProofreadersGroupName,
                ResourceTypeId = nameof(Group),
                ParentID = parentUnitId
            };
            db.Group.Add(group);
            await db.SaveChangesAsync();
            return group.Id;
        }

        private static Task<bool> GroupHas(ApplicationDbContext db, long groupId, long? resourceId, string permissionId) =>
            db.GrantedGroupPermissions.AnyAsync(p => p.GroupId == groupId && p.ResourceId == resourceId && p.PermissionId == permissionId);

        [Fact]
        public async Task Register_InAnotherLab_GivesTheProofreadersAccessAndRead()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);
            var proofreaders = await AddProofreadersAsync(db, h.OtherLabId);

            var result = await Register(h, h.LabId);
            var context = await db.AnnotationContexts.SingleAsync(c => c.Id == result.AnnotationContextId);

            Assert.True(await GroupHas(db, proofreaders, context.Id, AnnotationContextPermission.Access.Id()));
            Assert.True(await GroupHas(db, proofreaders, context.AnnotationServerId, AnnotationServerPermission.Read.Id()));
            Assert.False(await GroupHas(db, proofreaders, context.AnnotationServerId, AnnotationServerPermission.Annotate.Id()));
        }

        [Fact]
        public async Task Register_InTheProofreadersOwnLab_GrantsThemNothing()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);
            var proofreaders = await AddProofreadersAsync(db, h.LabId);

            await Register(h, h.LabId);

            Assert.False(await db.GrantedGroupPermissions.AnyAsync(p => p.GroupId == proofreaders));
        }

        [Fact]
        public async Task Register_Repeated_GivesTheProofreadersAccessToAVolumeRegisteredBeforeTheRule()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);
            var first = await Register(h, h.LabId);
            var proofreaders = await AddProofreadersAsync(db, h.OtherLabId);

            var again = await Register(h, h.LabId);
            await Register(h, h.LabId);

            Assert.Equal(VolumeRegistrationStatus.Existing, again.Status);
            Assert.Equal(1, await db.GrantedGroupPermissions.CountAsync(p =>
                p.GroupId == proofreaders && p.ResourceId == first.AnnotationContextId && p.PermissionId == AnnotationContextPermission.Access.Id()));
        }

        [Fact]
        public async Task Register_WithoutTheProofreadersGroup_StillSucceeds()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);

            var result = await Register(h, h.LabId);

            Assert.Equal(VolumeRegistrationStatus.Created, result.Status);
            Assert.False(await db.GrantedGroupPermissions.AnyAsync(p => p.ResourceId == result.AnnotationContextId));
        }

        [Fact]
        public async Task Register_SameUrlSameUnit_ReturnsExisting()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);
            var first = await Register(h, h.LabId);

            var again = await Register(h, h.LabId, name: "A different name", url: Url.ToUpperInvariant().Replace("HTTPS:", "https:"));

            Assert.Equal(VolumeRegistrationStatus.Existing, again.Status);
            Assert.False(again.Created);
            Assert.Equal(first.AnnotationContextId, again.AnnotationContextId);
            Assert.Equal(first.VolumeId, again.VolumeId);
            Assert.Equal(1, await db.AnnotationContexts.CountAsync());
        }

        [Fact]
        public async Task Register_UrlUnderAnotherUnit_IsAConflict()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);
            var other = CatalogDb.AddVolume(db, "Elsewhere", Url);
            other.ParentID = h.OtherLabId;
            await db.SaveChangesAsync();

            var result = await Register(h, h.LabId);

            Assert.Equal(VolumeRegistrationStatus.UrlRegisteredElsewhere, result.Status);
            Assert.Equal(1, await db.AnnotationContexts.CountAsync());
        }

        [Fact]
        public async Task Register_MatchesAMirrorUrl()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);
            var first = await Register(h, h.LabId);
            var mirror = "https://mirror.example/NewVol/Volume.VikingXML";
            db.VolumeMirrors.Add(new VolumeMirror { VolumeId = first.VolumeId.Value, VikingXmlUrl = new Uri(mirror), Priority = 1 });
            await db.SaveChangesAsync();

            var again = await Register(h, h.LabId, url: mirror);

            Assert.Equal(VolumeRegistrationStatus.Existing, again.Status);
            Assert.Equal(first.AnnotationContextId, again.AnnotationContextId);
        }

        [Fact]
        public async Task Register_UnitNotAllowed_IsRefused()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);

            Assert.Equal(VolumeRegistrationStatus.UnitNotAllowed, (await Register(h, h.OtherLabId)).Status);
            Assert.Equal(VolumeRegistrationStatus.UnitNotAllowed, (await Register(h, 999999)).Status);
            Assert.Equal(0, await db.AnnotationContexts.CountAsync());
        }

        [Fact]
        public async Task Register_UnreadableVikingXml_CreatesNothing()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);
            h.Xml.Fail = true;

            var result = await Register(h, h.LabId);

            Assert.Equal(VolumeRegistrationStatus.VikingXmlUnavailable, result.Status);
            Assert.False(string.IsNullOrEmpty(result.Error));
            Assert.Equal(0, await db.AnnotationContexts.CountAsync());
            Assert.Equal(0, await db.Volumes.CountAsync());
        }

        [Fact]
        public async Task Register_UnparsableVikingXml_CreatesNothing()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);
            h.Xml[Url] = "<not xml";

            Assert.Equal(VolumeRegistrationStatus.VikingXmlUnavailable, (await Register(h, h.LabId)).Status);
            Assert.Equal(0, await db.AnnotationContexts.CountAsync());
        }

        [Fact]
        public async Task Register_NameTaken_IsAConflict()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);
            CatalogDb.AddVolume(db, "NewVol", "https://images.example/Other/Volume.VikingXML");

            Assert.Equal(VolumeRegistrationStatus.NameTaken, (await Register(h, h.LabId)).Status);
        }

        [Theory]
        [InlineData(null)]
        [InlineData(" ")]
        public async Task Register_RequiresApprovedBy(string approvedBy)
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);

            Assert.Equal(VolumeRegistrationStatus.Invalid, (await Register(h, h.LabId, approvedBy: approvedBy)).Status);
            Assert.Equal(0, await db.AnnotationContexts.CountAsync());
        }

        [Fact]
        public async Task Register_RejectsNonHttpUrl()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);

            Assert.Equal(VolumeRegistrationStatus.Invalid, (await Register(h, h.LabId, url: "file:///nas/Volume.VikingXML")).Status);
        }

        [Fact]
        public async Task Find_ReturnsRegisteredVolume_OnlyInAllowedUnits()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);
            var created = await Register(h, h.LabId);
            var elsewhereUrl = "https://images.example/Elsewhere/Volume.VikingXML";
            var other = CatalogDb.AddVolume(db, "Elsewhere", elsewhereUrl);
            other.ParentID = h.OtherLabId;
            await db.SaveChangesAsync();

            var found = await h.Service().FindAsync(new Uri(Url));
            Assert.Equal(created.AnnotationContextId, found.AnnotationContextId);
            Assert.Equal(created.VolumeId, found.VolumeId);
            Assert.False(found.Created);

            Assert.Null(await h.Service().FindAsync(new Uri(elsewhereUrl)));
            Assert.Null(await h.Service().FindAsync(new Uri("https://images.example/Unknown.VikingXML")));
        }

        [Fact]
        public async Task ListOrganizationalUnits_ListsEveryUnit_VolumesOnlyForAllowedOnes()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);
            var created = await Register(h, h.LabId);
            // A disabled preferred mirror: the list gives the highest-priority enabled one.
            var volume = await db.Volumes.Include(v => v.Mirrors).SingleAsync(v => v.Id == created.VolumeId);
            volume.Mirrors.Single().Enabled = false;
            volume.Mirrors.Add(new VolumeMirror { VikingXmlUrl = new Uri("https://mirror.example/B.VikingXML"), Priority = 5 });
            volume.Mirrors.Add(new VolumeMirror { VikingXmlUrl = new Uri("https://mirror.example/A.VikingXML"), Priority = 2 });
            var other = CatalogDb.AddVolume(db, "Elsewhere", "https://images.example/Elsewhere/Volume.VikingXML");
            other.ParentID = h.OtherLabId;
            await db.SaveChangesAsync();
            await new AnnotationServerCatalogSync(db, h.Xml).ApplyAsync(other, new VikingXmlFetchResult
            {
                Url = other.Endpoint,
                Entry = VikingXmlCatalog.Parse(CatalogXml.ImageOnly("Elsewhere", "https://images.example/Elsewhere"))
            });

            var units = await h.Service().ListOrganizationalUnitsAsync();

            Assert.Equal(2, units.Count);
            var lab = units.Single(u => u.OrganizationalUnitId == h.LabId);
            Assert.True(lab.Allowed);
            var listed = Assert.Single(lab.Volumes);
            Assert.Equal(created.VolumeId, listed.VolumeId);
            Assert.Equal("NewVol", listed.Name);
            Assert.Equal(new Uri("https://mirror.example/A.VikingXML"), listed.VikingXmlUrl);

            var otherUnit = units.Single(u => u.OrganizationalUnitId == h.OtherLabId);
            Assert.False(otherUnit.Allowed);
            Assert.Empty(otherUnit.Volumes);
        }

        private static Task<VolumeRegistrationResult> CreateUnit(Harness h, string name, string ownerEmail = null, string approvedBy = ApprovedBy) =>
            h.Service().CreateOrganizationalUnitAsync(name, ownerEmail ?? h.OwnerEmail, approvedBy, ClientId, h.SendInvite);

        [Fact]
        public async Task CreateUnit_MakesOwnerAndSiteAdminsAdministrators_AndAllowsIt()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);

            var result = await CreateUnit(h, "Capture Lab");

            Assert.Equal(VolumeRegistrationStatus.Created, result.Status);
            Assert.Equal("granted", result.Owner);
            var unit = await db.OrgUnit.SingleAsync(o => o.Id == result.OrganizationalUnitId);
            Assert.Null(unit.ParentID);
            Assert.True(await db.GrantedUserPermissions.AnyAsync(p =>
                p.UserId == h.OwnerId && p.ResourceId == unit.Id && p.PermissionId == OrgUnitPermission.Admin.Id()));
            Assert.True(await db.GrantedUserPermissions.AnyAsync(p =>
                p.UserId == h.SiteAdminId && p.ResourceId == unit.Id && p.PermissionId == OrgUnitPermission.Admin.Id()));

            // Allowed without a configuration change, through the marker group (which grants nothing).
            Assert.Contains(unit.Id, await h.Service().AllowedUnitIdsAsync());
            var group = await db.Group.SingleAsync(g => g.Name == VolumeRegistrationService.RegisteredUnitsGroupName);
            Assert.False(await db.GrantedGroupPermissions.AnyAsync(p => p.GroupId == group.Id));
            Assert.Equal(VolumeRegistrationStatus.Created, (await Register(h, unit.Id)).Status);
        }

        [Fact]
        public async Task CreateUnit_Repeated_ReturnsExisting_AndRestoresTheOwnerGrant()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);
            var first = await CreateUnit(h, "Capture Lab");
            db.GrantedUserPermissions.RemoveRange(db.GrantedUserPermissions.Where(p =>
                p.UserId == h.OwnerId && p.ResourceId == first.OrganizationalUnitId));
            await db.SaveChangesAsync();

            var again = await CreateUnit(h, "Capture Lab");

            Assert.Equal(VolumeRegistrationStatus.Existing, again.Status);
            Assert.False(again.Created);
            Assert.Equal(first.OrganizationalUnitId, again.OrganizationalUnitId);
            Assert.True(await db.GrantedUserPermissions.AnyAsync(p =>
                p.UserId == h.OwnerId && p.ResourceId == first.OrganizationalUnitId && p.PermissionId == OrgUnitPermission.Admin.Id()));
            Assert.Equal(1, await db.OrgUnit.CountAsync(o => o.Name == "Capture Lab"));
        }

        [Fact]
        public async Task CreateUnit_NameOfAUnitThisClientDidNotCreate_IsAConflict()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);
            var other = await db.OrgUnit.SingleAsync(o => o.Id == h.OtherLabId);

            var result = await CreateUnit(h, other.Name);

            Assert.Equal(VolumeRegistrationStatus.NameTaken, result.Status);
            Assert.False(await db.GrantedUserPermissions.AnyAsync(p => p.UserId == h.OwnerId && p.ResourceId == h.OtherLabId));
        }

        private const string NewOwner = "new.owner@example.org";

        [Fact]
        public async Task CreateUnit_UnknownOwner_CreatesTheUnit_AndEmailsAUnitOnlyInvite()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);

            var result = await CreateUnit(h, "Capture Lab", ownerEmail: NewOwner);

            Assert.Equal(VolumeRegistrationStatus.Created, result.Status);
            Assert.Equal("invited", result.Owner);
            var sent = Assert.Single(h.SentInvites);
            Assert.Equal((NewOwner, "Capture Lab"), (sent.Email, sent.Unit));
            var invite = await db.CollaboratorInvites.SingleAsync(i => i.Token == sent.Token);
            Assert.Equal(result.OrganizationalUnitId, invite.OrganizationalUnitId);
            Assert.Null(invite.AnnotationContextId);
            Assert.Equal(invite.ExpiresAtUtc, result.InviteExpiresUtc);
            Assert.Contains(result.OrganizationalUnitId.Value, await h.Service().AllowedUnitIdsAsync());
        }

        [Fact]
        public async Task CreateUnit_UnknownOwner_Repeated_SendsNoSecondEmail()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);
            var first = await CreateUnit(h, "Capture Lab", ownerEmail: NewOwner);

            var again = await CreateUnit(h, "Capture Lab", ownerEmail: NewOwner);

            Assert.Equal(VolumeRegistrationStatus.Existing, again.Status);
            Assert.Equal("invited", again.Owner);
            Assert.Equal(first.OrganizationalUnitId, again.OrganizationalUnitId);
            Assert.Single(h.SentInvites);
            Assert.Equal(1, await db.CollaboratorInvites.CountAsync());
        }

        [Fact]
        public async Task CreateUnit_UnknownOwner_ExpiredInvite_IsSentAgain()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);
            await CreateUnit(h, "Capture Lab", ownerEmail: NewOwner);
            var old = await db.CollaboratorInvites.SingleAsync();
            old.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();

            var again = await CreateUnit(h, "Capture Lab", ownerEmail: NewOwner);

            Assert.Equal(VolumeRegistrationStatus.Existing, again.Status);
            Assert.Equal(2, h.SentInvites.Count);
            Assert.True(again.InviteExpiresUtc > DateTime.UtcNow);
        }

        [Fact]
        public async Task CreateUnit_UnknownOwner_EmailFails_CreatesNothing()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);
            var before = await db.OrgUnit.CountAsync();
            h.FailInviteEmail = true;

            var result = await CreateUnit(h, "Capture Lab", ownerEmail: NewOwner);

            Assert.Equal(VolumeRegistrationStatus.InviteEmailFailed, result.Status);
            Assert.Equal(before, await db.OrgUnit.CountAsync());
            Assert.False(await db.CollaboratorInvites.AnyAsync());
        }

        [Theory]
        [InlineData("not an email")]
        [InlineData("someone@localhost")]
        [InlineData("Name <someone@example.org>")]
        public async Task CreateUnit_OwnerEmailNotAnAddress_IsRefused(string email)
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);
            var before = await db.OrgUnit.CountAsync();

            var result = await CreateUnit(h, "Capture Lab", ownerEmail: email);

            Assert.Equal(VolumeRegistrationStatus.InvalidOwnerEmail, result.Status);
            Assert.Equal(before, await db.OrgUnit.CountAsync());
            Assert.Empty(h.SentInvites);
        }

        [Fact]
        public async Task UnitInvite_Redeemed_MakesTheOwnerAdministrator_WithReadOnTheUnitsVolumes()
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);
            var unit = await CreateUnit(h, "Capture Lab", ownerEmail: NewOwner);
            var volume = await Register(h, unit.OrganizationalUnitId.Value);
            var context = await db.AnnotationContexts.SingleAsync(c => c.Id == volume.AnnotationContextId);
            var newUserId = db.CreateUser("newowner", "NewOwnerPass1!", NewOwner);
            await db.SaveChangesAsync();

            var onboarding = new CollaboratorOnboardingService(db, new ResourceProvisioningService(db), CreateUserManager(db));
            Assert.Equal("You are joining organization Capture Lab as its administrator.",
                (await onboarding.GetInviteInfoAsync(h.SentInvites[0].Token)).JoiningMessage);
            await onboarding.RedeemInviteAsync(h.SentInvites[0].Token, newUserId, NewOwner);

            Assert.True(await db.GrantedUserPermissions.AnyAsync(p =>
                p.UserId == newUserId && p.ResourceId == unit.OrganizationalUnitId && p.PermissionId == OrgUnitPermission.Admin.Id()));
            Assert.True(await db.GrantedUserPermissions.AnyAsync(p =>
                p.UserId == newUserId && p.ResourceId == context.Id && p.PermissionId == AnnotationContextPermission.Access.Id()));
            Assert.True(await db.GrantedUserPermissions.AnyAsync(p =>
                p.UserId == newUserId && p.ResourceId == context.AnnotationServerId && p.PermissionId == AnnotationServerPermission.Read.Id()));
            Assert.False(await db.GrantedUserPermissions.AnyAsync(p =>
                p.UserId == newUserId && p.ResourceId == context.AnnotationServerId && p.PermissionId == AnnotationServerPermission.Annotate.Id()));
        }

        [Theory]
        [InlineData("capture-watcher:auto")]
        [InlineData(" Capture-Watcher:anything")]
        public async Task CreateUnit_RefusesAutomaticApproval_ButVolumesAcceptIt(string approvedBy)
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);
            var before = await db.OrgUnit.CountAsync();

            Assert.Equal(VolumeRegistrationStatus.Invalid, (await CreateUnit(h, "Capture Lab", approvedBy: approvedBy)).Status);
            Assert.Equal(before, await db.OrgUnit.CountAsync());

            // The same marker is fine for an automatic volume create in an allowed unit.
            Assert.Equal(VolumeRegistrationStatus.Created, (await Register(h, h.LabId, approvedBy: approvedBy)).Status);
        }

        [Theory]
        [InlineData("", "owner")]
        [InlineData("Lab", "")]
        public async Task CreateUnit_RequiresNameOwnerAndApprovedBy(string name, string owner)
        {
            await using var db = CatalogDb.Create();
            var h = await SeedAsync(db);

            Assert.Equal(VolumeRegistrationStatus.Invalid,
                (await h.Service().CreateOrganizationalUnitAsync(name, owner == "owner" ? h.OwnerEmail : owner, ApprovedBy, ClientId, h.SendInvite)).Status);
            Assert.Equal(VolumeRegistrationStatus.Invalid, (await CreateUnit(h, "Lab X", approvedBy: null)).Status);
        }
    }

    /// <summary>The create paths on SQL Server, where they run in a transaction.</summary>
    public class VolumeRegistrationSqlTests : IClassFixture<CreateDropDatabaseFixture>
    {
        private readonly ApplicationDbContext _db;

        public VolumeRegistrationSqlTests(CreateDropDatabaseFixture fixture)
        {
            _db = fixture.DataContext;
        }

        [Fact]
        public async Task CreateUnitThenRegisterVolume_OnSqlServer()
        {
            var h = await VolumeRegistrationTests.SeedAsync(_db);
            var unitName = "Capture Lab " + Guid.NewGuid().ToString("N").Substring(0, 6);
            var url = $"https://images.example/{Guid.NewGuid():N}/Volume.VikingXML";
            h.Xml[url] = h.Xml[VolumeRegistrationTests.Url];

            var unit = await h.Service().CreateOrganizationalUnitAsync(unitName, h.OwnerEmail,
                VolumeRegistrationTests.ApprovedBy, VolumeRegistrationTests.ClientId, h.SendInvite);
            Assert.Equal(VolumeRegistrationStatus.Created, unit.Status);
            Assert.Equal(VolumeRegistrationStatus.Existing, (await h.Service().CreateOrganizationalUnitAsync(unitName, h.OwnerEmail,
                VolumeRegistrationTests.ApprovedBy, VolumeRegistrationTests.ClientId, h.SendInvite)).Status);

            var volumeName = "Vol " + Guid.NewGuid().ToString("N").Substring(0, 6);
            var created = await h.Service().RegisterAsync(unit.OrganizationalUnitId.Value, volumeName, null, new Uri(url),
                VolumeRegistrationTests.ApprovedBy, VolumeRegistrationTests.ClientId);
            Assert.Equal(VolumeRegistrationStatus.Created, created.Status);
            Assert.NotNull(created.VolumeId);
            Assert.True(await _db.IsUserPermitted(created.AnnotationContextId.Value, h.OwnerId, AnnotationContextPermission.Access.Id()));

            var again = await h.Service().RegisterAsync(unit.OrganizationalUnitId.Value, volumeName, null, new Uri(url),
                VolumeRegistrationTests.ApprovedBy, VolumeRegistrationTests.ClientId);
            Assert.Equal(VolumeRegistrationStatus.Existing, again.Status);
            Assert.Equal(created.AnnotationContextId, again.AnnotationContextId);

            var listed = (await h.Service().ListOrganizationalUnitsAsync()).Single(u => u.OrganizationalUnitId == unit.OrganizationalUnitId);
            Assert.True(listed.Allowed);
            Assert.Equal(created.VolumeId, Assert.Single(listed.Volumes).VolumeId);
        }

        [Fact]
        public async Task UnreadableVikingXml_CreatesNothing_OnSqlServer()
        {
            var h = await VolumeRegistrationTests.SeedAsync(_db);
            h.Xml.Fail = true;
            var before = await _db.AnnotationContexts.CountAsync();

            var result = await h.Service().RegisterAsync(h.LabId, "Unreadable " + Guid.NewGuid().ToString("N").Substring(0, 6), null,
                new Uri($"https://images.example/{Guid.NewGuid():N}/Volume.VikingXML"),
                VolumeRegistrationTests.ApprovedBy, VolumeRegistrationTests.ClientId);

            Assert.Equal(VolumeRegistrationStatus.VikingXmlUnavailable, result.Status);
            Assert.Equal(before, await _db.AnnotationContexts.CountAsync());
        }
    }

    public class OAuthTokenClientScopeTests
    {
        [Theory]
        [InlineData(new[] { "identity.volumes.create" }, true)]
        [InlineData(new[] { "Viking.Annotation", "identity.volumes.create" }, true)]
        [InlineData(new[] { "Viking.Annotation identity.volumes.create" }, true)]
        [InlineData(new[] { "identity.volumes.create.extra" }, false)]
        [InlineData(new[] { "Viking.Annotation" }, false)]
        [InlineData(new string[0], false)]
        public void HasScope_ReadsSeparateAndSpaceSeparatedClaims(string[] scopeClaims, bool expected)
        {
            var user = new ClaimsPrincipal(new ClaimsIdentity(scopeClaims.Select(s => new Claim("scope", s)), "test"));
            Assert.Equal(expected, OAuthTokenClient.HasScope(user, IdentityApiResources.VolumeCreateScope));
        }
    }
}
