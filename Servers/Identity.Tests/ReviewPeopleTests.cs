using System;
using System.Linq;
using System.Threading.Tasks;
using Viking.Identity.Data;
using Viking.Identity.Models;
using Xunit;

namespace TestIdentityModel
{
    /// <summary>The people list of GET /api/review-people: accounts that can sign in, in the management site's people order.</summary>
    public class ReviewPeopleTests : IClassFixture<InMemoryIdentityFixture>
    {
        private readonly ApplicationDbContext _db;

        public ReviewPeopleTests(InMemoryIdentityFixture fixture)
        {
            _db = fixture.DataContext;
        }

        private async Task<string> UserAsync(bool confirmed, string family)
        {
            var name = "p-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            var id = _db.CreateUser(name, "None", name + "@example.com", "Given", family);
            _db.Users.Find(id).EmailConfirmed = confirmed;
            await _db.SaveChangesAsync();
            return id;
        }

        [Fact]
        public async Task ListsConfirmedAccountsOnly_InPeopleOrder()
        {
            var zed = await UserAsync(true, "Zed" + Guid.NewGuid().ToString("N"));
            var abe = await UserAsync(true, "Abe" + Guid.NewGuid().ToString("N"));
            var unconfirmed = await UserAsync(false, "Mid" + Guid.NewGuid().ToString("N"));

            var ids = (await _db.ReviewPeopleAsync()).Select(u => u.Id).ToList();

            Assert.Contains(zed, ids);
            Assert.Contains(abe, ids);
            Assert.DoesNotContain(unconfirmed, ids);
            Assert.True(ids.IndexOf(abe) < ids.IndexOf(zed));

            var all = await _db.ReviewPeopleAsync();
            Assert.Equal(all.ByPerson().Select(u => u.Id), all.Select(u => u.Id));
        }
    }
}
