using Viking.Identity.Server.Extensions;

namespace Viking.Identity.Server.WebManagement.Models
{
    /// <summary>Length limits the account forms validate, defined once for every view model.</summary>
    public static class FieldLimits
    {
        /// <summary>The rules themselves are in <see cref="IdentityPolicy"/>.</summary>
        public const int PasswordMinLength = IdentityPolicy.PasswordMinLength;
        public const int PasswordMaxLength = IdentityPolicy.PasswordMaxLength;
        /// <summary>Username limits on the registration form; ASP.NET Core Identity template values.</summary>
        public const int UsernameMinLength = 6;
        public const int UsernameMaxLength = 100;
        /// <summary>An authenticator code: 6 digits (RFC 6238 default), plus one separator a user may type.</summary>
        public const int AuthenticatorCodeMinLength = 6;
        public const int AuthenticatorCodeMaxLength = 7;
        public const string LengthMessage = "The {0} must be at least {2} and at max {1} characters long.";
    }
}
