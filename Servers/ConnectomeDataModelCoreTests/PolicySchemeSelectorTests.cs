using System.Collections.Generic;
using FsCheck;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using gRPCAnnotationService;
using Xunit;

namespace ConnectomeDataModelCoreTests
{
    /// <summary>
    /// Pins <see cref="PolicySchemeSelector"/>'s classification of a request's Authorization header into the JWT
    /// bearer scheme, the introspection scheme, or no match (see the type's own doc comment for why a dot in the
    /// credential decides JWT versus opaque reference token). Startup.cs itself is not touched; this covers only
    /// the selector it wires into <c>ForwardDefaultSelector</c>.
    /// </summary>
    public class PolicySchemeSelectorTests
    {
        private static HttpContext ContextWithAuthorization(string header)
        {
            var context = new DefaultHttpContext();
            if (header != null)
                context.Request.Headers["Authorization"] = header;
            return context;
        }

        public static IEnumerable<object[]> SchemeAndCredentialCases() => new[]
        {
            new object[] { null, "", "" },
            new object[] { "", "", "" },
            new object[] { "Bearer", "", "" },
            new object[] { "Bearer a b", "", "" },
            new object[] { "Bearer abc.def.ghi", "Bearer", "abc.def.ghi" },
            new object[] { "Basic dXNlcjpwYXNz", "Basic", "dXNlcjpwYXNz" },
            new object[] { "Bearer  opaque-token", "Bearer", "opaque-token" },
        };

        /// <summary>No header, a wrong part count, and a well-formed two-part header, by <see cref="SchemeAndCredentialCases"/>.</summary>
        [Theory]
        [MemberData(nameof(SchemeAndCredentialCases))]
        public void GetSchemeAndCredentialSplitsTheHeader(string header, string expectedScheme, string expectedCredential)
        {
            var (scheme, credential) = PolicySchemeSelector.GetSchemeAndCredential(ContextWithAuthorization(header));

            Assert.Equal((expectedScheme, expectedCredential), (scheme, credential));
        }

        public static IEnumerable<object[]> SchemeSelectorCases() => new[]
        {
            new object[] { null, null },
            new object[] { "Basic dXNlcjpwYXNz", null },
            new object[] { "Bearer", null },
            new object[] { "Bearer a b", null },
            new object[] { "Bearer abc.def.ghi", JwtBearerDefaults.AuthenticationScheme },
            new object[] { "bearer abc.def.ghi", JwtBearerDefaults.AuthenticationScheme },
            new object[] { "Bearer opaque-reference-token", PolicySchemeSelector.IntrospectionScheme },
            new object[] { "BEARER opaque-reference-token", PolicySchemeSelector.IntrospectionScheme },
        };

        /// <summary>
        /// Every branch <see cref="PolicySchemeSelector.SchemeSelector"/> can take: no header, a non-Bearer scheme,
        /// a malformed header, a dotted (JWT-shaped) Bearer credential, and an undotted (opaque) one, with the
        /// scheme name matched case-insensitively.
        /// </summary>
        [Theory]
        [MemberData(nameof(SchemeSelectorCases))]
        public void SchemeSelectorPicksTheSchemeFromTheHeader(string header, string expectedScheme)
        {
            Assert.Equal(expectedScheme, PolicySchemeSelector.SchemeSelector(ContextWithAuthorization(header)));
        }

        /// <summary>
        /// Across arbitrary Bearer credentials, a dot anywhere in the token always selects the JWT bearer scheme and
        /// its absence always selects introspection -- the one rule <see cref="PolicySchemeSelector.SchemeSelector"/>
        /// exists to apply.
        /// </summary>
        [Fact]
        public void SchemeSelectorFollowsTheDotRuleForAnyBearerCredential()
        {
            Prop.ForAll(Arb.From<string>().Filter(token => !string.IsNullOrEmpty(token) && !token.Contains(' ')), token =>
            {
                var expected = token.Contains('.') ? JwtBearerDefaults.AuthenticationScheme : PolicySchemeSelector.IntrospectionScheme;

                Assert.Equal(expected, PolicySchemeSelector.SchemeSelector(ContextWithAuthorization($"Bearer {token}")));
            }).QuickCheckThrowOnFailure();
        }
    }
}
