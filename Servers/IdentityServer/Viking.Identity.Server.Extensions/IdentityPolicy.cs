using Microsoft.AspNetCore.Identity;
using System;

namespace Viking.Identity.Server.Extensions
{
    /// <summary>
    /// Password and lockout rules, defined once for the Identity server, the Web API and the management site. James's
    /// decision, 2026-12-23 (q002325), on the values the standards give.
    /// </summary>
    public static class IdentityPolicy
    {
        /// <summary>NIST SP 800-63B-4: at least 15 characters when the password is the only factor. Applies when a password
        /// is set or changed; existing passwords keep working.</summary>
        public const int PasswordMinLength = 15;

        /// <summary>NIST SP 800-63B-4 asks to accept at least 64; 100 is the ASP.NET Core Identity template value.</summary>
        public const int PasswordMaxLength = 100;

        /// <summary>NIST SP 800-63B-4: at most 100 failed sign-ins in a row. A successful sign-in resets the count.</summary>
        public const int MaxFailedSignIns = 100;

        /// <summary>How long a lockout lasts. The ASP.NET Core Identity default; the standards give no number.</summary>
        public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

        public static void Configure(IdentityOptions options)
        {
            options.SignIn.RequireConfirmedEmail = true;

            options.Password.RequiredLength = PasswordMinLength;
            // NIST SP 800-63B-4 and OWASP ASVS 5.0: no required character types.
            options.Password.RequireUppercase = false;
            options.Password.RequireLowercase = false;
            options.Password.RequireDigit = false;
            options.Password.RequireNonAlphanumeric = false;
            options.Password.RequiredUniqueChars = 1;

            options.Lockout.MaxFailedAccessAttempts = MaxFailedSignIns;
            options.Lockout.DefaultLockoutTimeSpan = LockoutDuration;
        }
    }
}
