using System;
using System.Linq;
using System.Threading.Tasks;
using Duende.IdentityServer.EntityFramework.DbContexts;
using Duende.IdentityServer.EntityFramework.Entities;
using Duende.IdentityServer.EntityFramework.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Viking.Identity.Server.Extensions.Services;
using Xunit;

namespace TestIdentityModel
{
    /// <summary>
    /// An emailed password reset or an administrator's password set deletes every grant of that user and no one
    /// else's (review q001105).
    /// </summary>
    public class UserTokenRevocationTests
    {
        static PersistedGrantDbContext NewStore()
        {
            var options = new DbContextOptionsBuilder<PersistedGrantDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
            return new PersistedGrantDbContext(options) { StoreOptions = new OperationalStoreOptions() };
        }

        static PersistedGrant Grant(string key, string subjectId, string type) => new PersistedGrant
        {
            Key = key, Type = type, SubjectId = subjectId, ClientId = "sbfsem-tools",
            CreationTime = DateTime.UtcNow, Expiration = DateTime.UtcNow.AddDays(30), Data = "{}"
        };

        [Fact]
        public async Task RevokeAll_DeletesOnlyThatUsersGrants()
        {
            using var store = NewStore();
            store.PersistedGrants.AddRange(
                Grant("r1", "lost-device-user", "refresh_token"),
                Grant("a1", "lost-device-user", "reference_token"),
                Grant("r2", "other-user", "refresh_token"));
            await store.SaveChangesAsync();

            var revocation = new UserTokenRevocation(store, NullLogger<UserTokenRevocation>.Instance);
            int count = await revocation.RevokeAllAsync("lost-device-user", "a test");

            Assert.Equal(2, count);
            Assert.Equal(new[] { "r2" }, store.PersistedGrants.Select(g => g.Key).ToArray());
        }

        [Fact]
        public async Task RevokeAll_StoreUnreachable_ReturnsMinusOneWithoutThrowing()
        {
            var store = NewStore();
            store.Dispose();

            var revocation = new UserTokenRevocation(store, NullLogger<UserTokenRevocation>.Instance);

            Assert.Equal(-1, await revocation.RevokeAllAsync("lost-device-user", "a test"));
        }
    }
}
