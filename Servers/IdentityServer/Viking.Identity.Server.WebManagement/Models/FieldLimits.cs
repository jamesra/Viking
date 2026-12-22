namespace Viking.Identity.Server.WebManagement.Models
{
    /// <summary>Length limits the account forms validate, defined once for every view model.</summary>
    public static class FieldLimits
    {
        /// <summary>ASP.NET Core Identity's default <c>PasswordOptions.RequiredLength</c>; this site does not override it.</summary>
        public const int PasswordMinLength = 6;
        /// <summary>ASP.NET Core Identity template value.</summary>
        public const int PasswordMaxLength = 100;
        /// <summary>Username limits on the registration form; ASP.NET Core Identity template values.</summary>
        public const int UsernameMinLength = 6;
        public const int UsernameMaxLength = 100;
        /// <summary>An authenticator code: 6 digits (RFC 6238 default), plus one separator a user may type.</summary>
        public const int AuthenticatorCodeMinLength = 6;
        public const int AuthenticatorCodeMaxLength = 7;
        public const string LengthMessage = "The {0} must be at least {2} and at max {1} characters long.";
    }
}
