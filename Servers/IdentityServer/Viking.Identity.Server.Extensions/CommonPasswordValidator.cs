using Microsoft.AspNetCore.Identity;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Viking.Identity.Models;

namespace Viking.Identity.Server.Extensions
{
    /// <summary>
    /// Refuses a new password that is on a list of commonly used ones (NIST SP 800-63B-4; OWASP ASVS 5.0). The repository
    /// holds a placeholder list; building the Identity image replaces it with the latest SecLists copy (IdentityServer.Dockerfile).
    /// </summary>
    public sealed class CommonPasswordValidator : IPasswordValidator<ApplicationUser>
    {
        /// <summary>The list's name in the application's content root: one password a line.</summary>
        public const string FileName = "common-passwords.txt";

        private readonly HashSet<string> _common;

        /// <param name="passwords">Commonly used passwords. Shorter ones than the minimum length are refused anyway and not kept.</param>
        public CommonPasswordValidator(IEnumerable<string> passwords)
        {
            _common = passwords.Where(p => p.Length >= IdentityPolicy.PasswordMinLength).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Reads the list. A missing file stops the application at startup rather than skipping the check.</summary>
        public static CommonPasswordValidator FromFile(string path) => new(File.ReadLines(path));

        /// <summary>Passwords on the list that are long enough to be chosen.</summary>
        public int Count => _common.Count;

        public Task<IdentityResult> ValidateAsync(UserManager<ApplicationUser> manager, ApplicationUser user, string password) =>
            Task.FromResult(password is not null && _common.Contains(password)
                ? IdentityResult.Failed(new IdentityError
                {
                    Code = "CommonPassword",
                    Description = "This password is on a list of commonly used passwords. Choose another one, for example a few unrelated words."
                })
                : IdentityResult.Success);
    }
}
