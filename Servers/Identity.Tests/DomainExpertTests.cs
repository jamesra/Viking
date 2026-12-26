using System;
using System.Linq;
using System.Threading.Tasks;
using Viking.Identity.Data;
using Viking.Identity.Models;
using Xunit;

namespace TestIdentityModel
{
    /// <summary>
    /// The OrganizationalUnit Domain Expert permission and the site-defined Domain Experts and Administrators groups
    /// (James, 2026-12-14): the permission covers sub-units, the Domain Experts group covers every unit, the
    /// Administrator role alone confers nothing, and the Administrators group never stores a link.
    /// </summary>
    public class DomainExpertTests : IClassFixture<InMemoryIdentityFixture>
    {
        private readonly ApplicationDbContext _db;
        private readonly string _adminUserId;

        public DomainExpertTests(InMemoryIdentityFixture fixture)
        {
            _db = fixture.DataContext;
            _adminUserId = fixture.AdminUserId;
        }

        private static string Unique() => Guid.NewGuid().ToString("N").Substring(0, 8);

        /// <summary>A lab with one child and one grandchild unit, plus an unrelated lab.</summary>
        private async Task<(OrganizationalUnit lab, OrganizationalUnit child, OrganizationalUnit grandchild, OrganizationalUnit other)> TreeAsync()
        {
            var lab = new OrganizationalUnit { Name = "Lab-" + Unique(), ResourceTypeId = nameof(OrganizationalUnit) };
            var other = new OrganizationalUnit { Name = "Other-" + Unique(), ResourceTypeId = nameof(OrganizationalUnit) };
            _db.Resource.AddRange(lab, other);
            await _db.SaveChangesAsync();
            var child = new OrganizationalUnit { Name = "Child-" + Unique(), ResourceTypeId = nameof(OrganizationalUnit), ParentID = lab.Id };
            _db.Resource.Add(child);
            await _db.SaveChangesAsync();
            var grandchild = new OrganizationalUnit { Name = "Grandchild-" + Unique(), ResourceTypeId = nameof(OrganizationalUnit), ParentID = child.Id };
            _db.Resource.Add(grandchild);
            await _db.SaveChangesAsync();
            return (lab, child, grandchild, other);
        }

        private async Task<string> UserAsync()
        {
            var name = "u-" + Unique();
            var id = _db.CreateUser(name, "None", name + "@example.com");
            await _db.SaveChangesAsync();
            return id;
        }

        [Fact]
        public async Task GrantOnUnit_CoversItsSubUnitsOnly()
        {
            var (lab, child, grandchild, other) = await TreeAsync();
            var userId = await UserAsync();
            _db.GrantedUserPermissions.Add(new GrantedUserPermission { UserId = userId, ResourceId = child.Id, PermissionId = OrgUnitPermission.DomainExpert.Id() });
            await _db.SaveChangesAsync();

            var units = await _db.DomainExpertOrgUnitIdsAsync(userId);

            Assert.Contains(child.Id, units);
            Assert.Contains(grandchild.Id, units);
            Assert.DoesNotContain(lab.Id, units);
            Assert.DoesNotContain(other.Id, units);

            Assert.True(await _db.IsUserPermittedEffectiveAsync(grandchild, userId, OrgUnitPermission.DomainExpert.Id()));
            Assert.False(await _db.IsUserPermittedEffectiveAsync(lab, userId, OrgUnitPermission.DomainExpert.Id()));
        }

        [Fact]
        public async Task GrantThroughAGroup_CoversSubUnits()
        {
            var (_, child, grandchild, _) = await TreeAsync();
            var userId = await UserAsync();
            var group = new Group { Name = "Experts-" + Unique() };
            _db.Group.Add(group);
            await _db.SaveChangesAsync();
            _db.UserToGroupAssignments.Add(new UserToGroupAssignment { GroupId = group.Id, UserId = userId });
            _db.GrantedGroupPermissions.Add(new GrantedGroupPermission { GroupId = group.Id, ResourceId = child.Id, PermissionId = OrgUnitPermission.DomainExpert.Id() });
            await _db.SaveChangesAsync();

            var byType = await _db.UserResourcePermissionsByType(userId, new[] { nameof(OrganizationalUnit) });

            Assert.Contains(OrgUnitPermission.DomainExpert.Id(), byType[grandchild.Id]);
        }

        [Fact]
        public async Task DomainExpertsGroupMember_IsExpertOnEveryUnit()
        {
            var (lab, _, grandchild, other) = await TreeAsync();
            var userId = await UserAsync();
            _db.UserToGroupAssignments.Add(new UserToGroupAssignment { GroupId = Special.Groups.DomainExperts.Id, UserId = userId });
            await _db.SaveChangesAsync();

            var units = await _db.DomainExpertOrgUnitIdsAsync(userId);

            Assert.Contains(lab.Id, units);
            Assert.Contains(grandchild.Id, units);
            Assert.Contains(other.Id, units);
        }

        private async Task<string> VolumeAsync(OrganizationalUnit unit, string name = null)
        {
            name ??= "Vol-" + Unique();
            _db.AnnotationContexts.Add(new AnnotationContext { Name = name, ResourceTypeId = nameof(AnnotationContext), ParentID = unit?.Id });
            await _db.SaveChangesAsync();
            return name;
        }

        [Fact]
        public async Task Volumes_AreThoseOfTheGrantedUnitAndItsSubUnits()
        {
            var (lab, child, grandchild, other) = await TreeAsync();
            var userId = await UserAsync();
            _db.GrantedUserPermissions.Add(new GrantedUserPermission { UserId = userId, ResourceId = child.Id, PermissionId = OrgUnitPermission.DomainExpert.Id() });
            await _db.SaveChangesAsync();
            var onChild = await VolumeAsync(child);
            var onGrandchild = await VolumeAsync(grandchild);
            await VolumeAsync(lab);
            await VolumeAsync(other);
            await VolumeAsync(null);
            var ambiguous = await VolumeAsync(child);
            await VolumeAsync(other, ambiguous.ToUpperInvariant());

            var (siteWide, volumes) = await _db.DomainExpertVolumesAsync(userId);

            Assert.False(siteWide);
            Assert.Equal(new[] { onChild, onGrandchild }.OrderBy(n => n, StringComparer.OrdinalIgnoreCase), volumes);
        }

        [Fact]
        public async Task Volumes_OfADomainExpertsGroupMember_AreSiteWide()
        {
            var (_, _, grandchild, other) = await TreeAsync();
            var userId = await UserAsync();
            _db.UserToGroupAssignments.Add(new UserToGroupAssignment { GroupId = Special.Groups.DomainExperts.Id, UserId = userId });
            await _db.SaveChangesAsync();
            var first = await VolumeAsync(grandchild);
            var second = await VolumeAsync(other);

            var (siteWide, volumes) = await _db.DomainExpertVolumesAsync(userId);

            Assert.True(siteWide);
            Assert.Contains(first, volumes);
            Assert.Contains(second, volumes);
        }

        [Fact]
        public async Task Volumes_AreEmptyForAdministratorsAndUnknownPeople()
        {
            var (lab, _, _, _) = await TreeAsync();
            await VolumeAsync(lab);

            foreach (var id in new[] { _adminUserId, Guid.NewGuid().ToString(), null })
            {
                var (siteWide, volumes) = await _db.DomainExpertVolumesAsync(id);
                Assert.False(siteWide);
                Assert.Empty(volumes);
            }
        }

        [Fact]
        public async Task AdministratorRoleAlone_IsNotDomainExpert()
        {
            var (lab, _, _, _) = await TreeAsync();

            var byType = await _db.UserResourcePermissionsByType(_adminUserId, new[] { nameof(OrganizationalUnit) });

            Assert.Contains(OrgUnitPermission.Admin.Id(), byType[lab.Id]);
            Assert.DoesNotContain(OrgUnitPermission.DomainExpert.Id(), byType[lab.Id]);
            Assert.False(await _db.IsUserPermittedEffectiveAsync(lab, _adminUserId, OrgUnitPermission.DomainExpert.Id()));
            Assert.True(await _db.IsUserPermittedEffectiveAsync(lab, _adminUserId, OrgUnitPermission.Admin.Id()));
        }

        [Fact]
        public async Task AdministratorsGroup_RefusesStoredLinks()
        {
            var (lab, _, _, _) = await TreeAsync();
            var userId = await UserAsync();

            _db.UserToGroupAssignments.Add(new UserToGroupAssignment { GroupId = Special.Groups.Administrators.Id, UserId = userId });
            await Assert.ThrowsAsync<InvalidOperationException>(() => _db.SaveChangesAsync());
            _db.ChangeTracker.Clear();

            _db.GrantedGroupPermissions.Add(new GrantedGroupPermission { GroupId = Special.Groups.Administrators.Id, ResourceId = lab.Id, PermissionId = OrgUnitPermission.Admin.Id() });
            await Assert.ThrowsAsync<InvalidOperationException>(() => _db.SaveChangesAsync());
            _db.ChangeTracker.Clear();

            _db.GroupToGroupAssignments.Add(new GroupToGroupAssignment { ContainerGroupId = Special.Groups.Everyone.Id, MemberGroupId = Special.Groups.Administrators.Id });
            await Assert.ThrowsAsync<InvalidOperationException>(() => _db.SaveChangesAsync());
            _db.ChangeTracker.Clear();

            Assert.False(_db.UserToGroupAssignments.Any(a => a.GroupId == Special.Groups.Administrators.Id));
        }

        [Fact]
        public void SiteDefinedGroups_AreSeeded()
        {
            Assert.Equal("Domain Experts", _db.Group.Single(g => g.Id == Special.Groups.DomainExperts.Id).Name);
            Assert.Equal("Administrators", _db.Group.Single(g => g.Id == Special.Groups.Administrators.Id).Name);
            Assert.True(Special.Groups.IsSiteDefined(Special.Groups.Administrators.Id));
            Assert.True(Special.Groups.IsSoftware(Special.Groups.RegisteredUnitsName));
        }
    }
}
