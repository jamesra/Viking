using System;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Security.Claims;
using Annotation.Identity;
using Microsoft.IdentityModel.Tokens;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ServiceTest
{
    /// <summary>
    /// An expired sign-in is refused with a "sign-in expired" fault rather than read anonymously and denied on save
    /// (review q001375).
    /// </summary>
    [TestClass]
    public class SignInExpiredTests
    {
        private static readonly SymmetricSecurityKey Key = new(new byte[32]) { KeyId = "test" };

        private static string Token(DateTime notBefore, DateTime expires) =>
            new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
                issuer: "https://identity.test/", audience: "annotation-service",
                claims: [new Claim("name", "annotator")], notBefore: notBefore, expires: expires,
                signingCredentials: new SigningCredentials(Key, SecurityAlgorithms.HmacSha256)));

        private static TokenValidationParameters Parameters() => new()
        {
            IssuerSigningKey = Key, ValidateIssuerSigningKey = true, ValidIssuer = "https://identity.test/",
            ValidAudience = "annotation-service", ValidateLifetime = true, ClockSkew = TimeSpan.FromMinutes(5)
        };

        [TestMethod]
        public void ExpiredTokenIsReportedAsExpired()
        {
            string token = Token(DateTime.UtcNow.AddHours(-2), DateTime.UtcNow.AddHours(-1));

            Assert.AreEqual(JwtMessageInspector.TokenCheck.Expired, JwtMessageInspector.Check(token, Parameters(), out var principal));
            Assert.IsNull(principal);
        }

        [TestMethod]
        public void CurrentTokenIsValid()
        {
            string token = Token(DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddHours(1));

            Assert.AreEqual(JwtMessageInspector.TokenCheck.Valid, JwtMessageInspector.Check(token, Parameters(), out var principal));
            Assert.AreEqual("annotator", principal.FindFirst("name").Value);
        }

        [TestMethod]
        public void WrongSignatureStillThrowsRatherThanReportingExpiry()
        {
            string token = Token(DateTime.UtcNow.AddHours(-2), DateTime.UtcNow.AddHours(-1));
            var parameters = Parameters();
            parameters.IssuerSigningKey = new SymmetricSecurityKey(Enumerable.Repeat((byte)1, 32).ToArray()) { KeyId = "test" };

            Assert.ThrowsException<SecurityTokenInvalidSignatureException>(() => JwtMessageInspector.Check(token, parameters, out _));
        }

        [TestMethod]
        public void AuthorizationManagersInspectorChecksLifetime()
        {
            // RoleAuthorizationManager uses the parameterless constructor; before q001375 it accepted expired tokens.
            Assert.IsTrue(new JwtMessageInspector().ValidatesLifetime);
        }

        [TestMethod]
        public void FaultSaysSignInExpired()
        {
            var fault = JwtMessageInspector.SignInExpiredFault();

            Assert.AreEqual(JwtMessageInspector.SignInExpiredCode, fault.Code.Name);
            StringAssert.Contains(fault.Message, "sign-in has expired");
        }
    }
}
