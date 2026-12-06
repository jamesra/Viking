using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Viking.Identity.Data;
using Viking.Identity.Models;
using Viking.Identity.Server.Extensions.Services;
using Xunit;

namespace TestIdentityModel
{
    /// <summary>The caller's groups behind <c>GET /Permissions/CurrentUserGroups</c> (<see cref="PermissionService.GetUserGroupsAsync"/>).</summary>
    public class CurrentUserGroupsTests
    {
        private static PermissionService Service(ApplicationDbContext db) =>
            new PermissionService(db, NullLogger<PermissionService>.Instance, new NoDebugLogging());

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

        [Fact]
        public async Task DirectGroupIsListedAsDirect()
        {
            using var db = CatalogDb.Create();
            var user = AddUser(db, "alice");
            var lab = AddGroup(db, "Lab");
            Assign(db, user, lab);

            var groups = await Service(db).GetUserGroupsAsync(user.Id);

            var only = Assert.Single(groups);
            Assert.Equal(lab.Id, only.Id);
            Assert.Equal("Lab", only.Name);
            Assert.True(only.Direct);
        }

        [Fact]
        public async Task NestedGroupsAreFlattenedAndNotDirect()
        {
            using var db = CatalogDb.Create();
            var user = AddUser(db, "alice");
            var lab = AddGroup(db, "Lab");
            var dept = AddGroup(db, "Department");
            var school = AddGroup(db, "School");
            var university = AddGroup(db, "University");
            Assign(db, user, lab);
            Nest(db, lab, dept);
            Nest(db, dept, school);
            Nest(db, school, university);

            var groups = await Service(db).GetUserGroupsAsync(user.Id);

            Assert.Equal(new[] { "Department", "Lab", "School", "University" }, groups.Select(g => g.Name));
            Assert.Equal(new[] { false, true, false, false }, groups.Select(g => g.Direct));
        }

        [Fact]
        public async Task GroupReachedTwoWaysIsListedOnce()
        {
            using var db = CatalogDb.Create();
            var user = AddUser(db, "alice");
            var labA = AddGroup(db, "Lab A");
            var labB = AddGroup(db, "Lab B");
            var dept = AddGroup(db, "Department");
            Assign(db, user, labA);
            Assign(db, user, labB);
            Assign(db, user, dept);
            Nest(db, labA, dept);
            Nest(db, labB, dept);

            var groups = await Service(db).GetUserGroupsAsync(user.Id);

            Assert.Equal(new[] { "Department", "Lab A", "Lab B" }, groups.Select(g => g.Name));
            Assert.All(groups, g => Assert.True(g.Direct));
        }

        [Fact]
        public async Task OtherUsersGroupsAreNotListed()
        {
            using var db = CatalogDb.Create();
            var alice = AddUser(db, "alice");
            var bob = AddUser(db, "bob");
            var aliceLab = AddGroup(db, "Alice Lab");
            var bobLab = AddGroup(db, "Bob Lab");
            var bobDept = AddGroup(db, "Bob Department");
            Assign(db, alice, aliceLab);
            Assign(db, bob, bobLab);
            Nest(db, bobLab, bobDept);

            var groups = await Service(db).GetUserGroupsAsync(alice.Id);

            Assert.Equal(new[] { aliceLab.Id }, groups.Select(g => g.Id));
        }

        [Fact]
        public async Task EveryoneIsListedFromItsAssignmentAndAnonymousIsLeftOut()
        {
            using var db = CatalogDb.Create();
            var user = AddUser(db, "alice");
            Assign(db, user, db.Group.Single(g => g.Id == Special.Groups.Everyone.Id));

            var groups = await Service(db).GetUserGroupsAsync(user.Id);

            var only = Assert.Single(groups);
            Assert.Equal(Special.Groups.Everyone.Id, only.Id);
            Assert.True(only.Direct);
        }

        [Fact]
        public async Task SameNamesAreOrderedById()
        {
            using var db = CatalogDb.Create();
            var user = AddUser(db, "alice");
            var first = AddGroup(db, "Lab");
            var second = AddGroup(db, "lab");
            var rc10 = AddGroup(db, "RC10");
            var rc2 = AddGroup(db, "RC2");
            Assign(db, user, rc10);
            Assign(db, user, second);
            Assign(db, user, rc2);
            Assign(db, user, first);

            var groups = await Service(db).GetUserGroupsAsync(user.Id);

            Assert.Equal(new[] { first.Id, second.Id, rc2.Id, rc10.Id }, groups.Select(g => g.Id));
        }

        [Fact(Timeout = 10000)]
        public async Task NestingCycleDoesNotLoop()
        {
            using var db = CatalogDb.Create();
            var user = AddUser(db, "alice");
            var a = AddGroup(db, "A");
            var b = AddGroup(db, "B");
            var c = AddGroup(db, "C");
            Assign(db, user, a);
            Nest(db, a, b);
            Nest(db, b, c);
            Nest(db, c, a);

            var groups = await Service(db).GetUserGroupsAsync(user.Id);

            Assert.Equal(new[] { "A", "B", "C" }, groups.Select(g => g.Name));
            Assert.Equal(new[] { true, false, false }, groups.Select(g => g.Direct));
        }
    }
}
