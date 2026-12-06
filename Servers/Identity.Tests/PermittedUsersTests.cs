using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Viking.Identity.Data;
using Viking.Identity.Models;
using Xunit;

namespace TestIdentityModel
{
    /// <summary>
    /// <see cref="ApplicationDBContextExtensions.GetPermittedUsersAsync"/> (Access managers on group Details, the org
    /// admin map on Manage) lists exactly the users <see cref="ApplicationDBContextExtensions.IsUserPermitted"/> permits.
    /// </summary>
    public class PermittedUsersTests
    {
        private static readonly string Permission = GroupPermission.AccessManager.Id();

        private static ApplicationUser AddUser(ApplicationDbContext db, string name)
        {
            var user = new ApplicationUser { Id = Guid.NewGuid().ToString(), UserName = name, GivenName = name, FamilyName = "Test" };
            db.Users.Add(user);
            db.SaveChanges();
            return user;
        }

        private static Group AddGroup(ApplicationDbContext db, string name)
        {
            var group = new Group { Name = name, ResourceTypeId = nameof(Group) };
            db.Group.Add(group);
            db.SaveChanges();
            return group;
        }

        private static void Assign(ApplicationDbContext db, ApplicationUser user, Group group)
        {
            db.UserToGroupAssignments.Add(new UserToGroupAssignment { UserId = user.Id, GroupId = group.Id });
            db.SaveChanges();
        }

        /// <summary>Makes <paramref name="member"/> a member of <paramref name="container"/>.</summary>
        private static void Nest(ApplicationDbContext db, Group member, Group container)
        {
            db.GroupToGroupAssignments.Add(new GroupToGroupAssignment { MemberGroupId = member.Id, ContainerGroupId = container.Id });
            db.SaveChanges();
        }

        /// <summary>A resource granted to <paramref name="grantee"/> only.</summary>
        private static Group GrantTo(ApplicationDbContext db, Group grantee)
        {
            var target = AddGroup(db, "Target of " + grantee.Name);
            db.GrantedGroupPermissions.Add(new GrantedGroupPermission { ResourceId = target.Id, GroupId = grantee.Id, PermissionId = Permission });
            db.SaveChanges();
            return target;
        }

        /// <summary>
        /// Lab &lt; Department &lt; School &lt; University (4 levels); Shared sits in Lab A and Lab B, both in
        /// Department (reached two ways); Cycle A and Cycle B contain each other, and Cycle B sits in School.
        /// Every group has one member; one user is in no group; one user is granted directly.
        /// </summary>
        [Fact]
        public async Task ListedUsersAreExactlyThePermittedUsers()
        {
            using var db = CatalogDb.Create();
            var lab = AddGroup(db, "Lab");
            var labA = AddGroup(db, "Lab A");
            var labB = AddGroup(db, "Lab B");
            var shared = AddGroup(db, "Shared");
            var dept = AddGroup(db, "Department");
            var school = AddGroup(db, "School");
            var university = AddGroup(db, "University");
            var cycleA = AddGroup(db, "Cycle A");
            var cycleB = AddGroup(db, "Cycle B");
            Nest(db, lab, dept);
            Nest(db, dept, school);
            Nest(db, school, university);
            Nest(db, shared, labA);
            Nest(db, shared, labB);
            Nest(db, labA, dept);
            Nest(db, labB, dept);
            Nest(db, cycleA, cycleB);
            Nest(db, cycleB, cycleA);
            Nest(db, cycleB, school);

            var groups = new[] { lab, labA, labB, shared, dept, school, university, cycleA, cycleB };
            var users = new List<ApplicationUser>();
            foreach (var g in groups)
            {
                var member = AddUser(db, "member of " + g.Name);
                Assign(db, member, g);
                users.Add(member);
            }
            users.Add(AddUser(db, "loner"));

            var targets = groups.Select(g => GrantTo(db, g)).ToList();

            var direct = AddUser(db, "direct");
            users.Add(direct);
            var directTarget = AddGroup(db, "Direct target");
            db.GrantedUserPermissions.Add(new GrantedUserPermission { ResourceId = directTarget.Id, UserId = direct.Id, PermissionId = Permission });
            db.SaveChanges();
            targets.Add(directTarget);

            foreach (var target in targets)
            {
                var listed = (await (await db.GetPermittedUsersAsync(target.Id, Permission)).ToListAsync()).Select(u => u.Id).ToHashSet();
                foreach (var user in users)
                {
                    bool permitted = await db.IsUserPermitted(target.Id, user.Id, Permission);
                    Assert.True(permitted == listed.Contains(user.Id),
                        $"{target.Name}: {user.UserName} permitted={permitted}, listed={listed.Contains(user.Id)}");
                }
            }

            // The walk goes down from the grantee: University's grant reaches everyone nested below it, Lab's reaches only Lab.
            var universityListed = await (await db.GetPermittedUsersAsync(targets[Array.IndexOf(groups, university)].Id, Permission)).CountAsync();
            Assert.Equal(groups.Length, universityListed);
            var labListed = await (await db.GetPermittedUsersAsync(targets[Array.IndexOf(groups, lab)].Id, Permission)).Select(u => u.UserName).ToListAsync();
            Assert.Equal(new[] { "member of Lab" }, labListed);
        }

        [Fact]
        public async Task AnonymousGrantListsEveryUser()
        {
            using var db = CatalogDb.Create();
            var alice = AddUser(db, "alice");
            var bob = AddUser(db, "bob");
            var target = GrantTo(db, db.Group.Single(g => g.Id == Special.Groups.Anonymous.Id));

            var listed = await (await db.GetPermittedUsersAsync(target.Id, Permission)).Select(u => u.Id).ToListAsync();

            Assert.Equal(new[] { alice.Id, bob.Id }.OrderBy(id => id), listed.OrderBy(id => id));
            Assert.True(await db.IsUserPermitted(target.Id, alice.Id, Permission));
            Assert.True(await db.IsUserPermitted(target.Id, bob.Id, Permission));
        }

        [Fact]
        public async Task EveryoneGrantListsItsAssignedMembers()
        {
            using var db = CatalogDb.Create();
            var everyone = db.Group.Single(g => g.Id == Special.Groups.Everyone.Id);
            var alice = AddUser(db, "alice");
            var bob = AddUser(db, "bob");
            Assign(db, alice, everyone);
            var target = GrantTo(db, everyone);

            var listed = await (await db.GetPermittedUsersAsync(target.Id, Permission)).Select(u => u.Id).ToListAsync();

            Assert.Equal(new[] { alice.Id }, listed);
            Assert.True(await db.IsUserPermitted(target.Id, alice.Id, Permission));
            Assert.False(await db.IsUserPermitted(target.Id, bob.Id, Permission));
        }
    }
}
