using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using System.Threading.Tasks;
using Viking.Identity.Models;
using Viking.Identity.Server.Extensions;
using Xunit;

namespace Identity.Tests
{
    /// <summary>The password rules <see cref="IdentityPolicy"/> gives every Identity app.</summary>
    public class IdentityPolicyTests
    {
        /// <summary>A few lower-case words are enough; no character types are required.</summary>
        [Theory]
        [InlineData(0, true)]
        [InlineData(-1, false)]
        public async Task OnlyTheLengthDecides(int fromMinimum, bool accepted)
        {
            ServiceCollection services = new();
            services.AddLogging();
            services.AddIdentityCore<ApplicationUser>(IdentityPolicy.Configure).AddUserStore<NoStore>();
            using ServiceProvider provider = services.BuildServiceProvider();
            var users = provider.GetRequiredService<UserManager<ApplicationUser>>();

            string password = new string('a', IdentityPolicy.PasswordMinLength + fromMinimum);
            IdentityResult result = await new PasswordValidator<ApplicationUser>().ValidateAsync(users, new ApplicationUser(), password);

            Assert.Equal(accepted, result.Succeeded);
        }

        /// <summary>A listed password is refused in any letter case; shorter entries are left to the length rule.</summary>
        [Theory]
        [InlineData("passwordpassword", false)]
        [InlineData("PasswordPassword", false)]
        [InlineData("passwordpassword1", true)]
        public async Task ListedPasswordsAreRefused(string password, bool accepted)
        {
            CommonPasswordValidator validator = new(["passwordpassword", "123456"]);

            Assert.Equal(1, validator.Count);
            Assert.Equal(accepted, (await validator.ValidateAsync(null, new ApplicationUser(), password)).Succeeded);
        }

        /// <summary>UserManager needs a store to exist; password validation never calls it.</summary>
        private sealed class NoStore : IUserStore<ApplicationUser>
        {
            public Task<IdentityResult> CreateAsync(ApplicationUser user, System.Threading.CancellationToken ct) => throw new System.NotSupportedException();
            public Task<IdentityResult> DeleteAsync(ApplicationUser user, System.Threading.CancellationToken ct) => throw new System.NotSupportedException();
            public Task<IdentityResult> UpdateAsync(ApplicationUser user, System.Threading.CancellationToken ct) => throw new System.NotSupportedException();
            public Task<ApplicationUser> FindByIdAsync(string id, System.Threading.CancellationToken ct) => throw new System.NotSupportedException();
            public Task<ApplicationUser> FindByNameAsync(string name, System.Threading.CancellationToken ct) => throw new System.NotSupportedException();
            public Task<string> GetNormalizedUserNameAsync(ApplicationUser user, System.Threading.CancellationToken ct) => throw new System.NotSupportedException();
            public Task<string> GetUserIdAsync(ApplicationUser user, System.Threading.CancellationToken ct) => throw new System.NotSupportedException();
            public Task<string> GetUserNameAsync(ApplicationUser user, System.Threading.CancellationToken ct) => throw new System.NotSupportedException();
            public Task SetNormalizedUserNameAsync(ApplicationUser user, string name, System.Threading.CancellationToken ct) => throw new System.NotSupportedException();
            public Task SetUserNameAsync(ApplicationUser user, string name, System.Threading.CancellationToken ct) => throw new System.NotSupportedException();
            public void Dispose() { }
        }
    }
}
