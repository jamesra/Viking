using System;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.Tokens;

namespace WebAnnotationTests
{
    /// <summary>
    /// Pins when the sign-in token is renewed (<see cref="TokenLifetime"/>, used by <see cref="TokenRenewal"/>): from the
    /// JWT's expiry, early enough to renew, at most two questions to the user per token, and a pause after a failure.
    /// </summary>
    [TestClass]
    public class TokenLifetimeTests
    {
        private static readonly DateTime Now = new(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);

        private static string Jwt(string payloadJson)
        {
            static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            return $"{B64("{\"alg\":\"RS256\"}")}.{B64(payloadJson)}.sig";
        }

        private static long Unix(DateTime utc) => (long)(utc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;

        [TestMethod]
        public void ExpiryComesFromTheTokenElseFromExpiresIn()
        {
            DateTime exp = Now.AddMinutes(60);
            Assert.AreEqual(exp, TokenLifetime.ExpiresAtUtc(Jwt($"{{\"exp\":{Unix(exp)}}}"), 10, Now));
            Assert.AreEqual(Now.AddSeconds(3600), TokenLifetime.ExpiresAtUtc("not.a-jwt", 3600, Now));
            Assert.IsNull(TokenLifetime.ExpiresAtUtc(null, 0, Now));
        }

        [TestMethod]
        public void AnHourTokenRenewsTwelveMinutesEarlyAndAShortOneAMinuteEarly()
        {
            Assert.AreEqual(Now.AddMinutes(48), TokenLifetime.RenewAtUtc(Now, Now.AddMinutes(60)));
            Assert.AreEqual(Now.AddMinutes(2), TokenLifetime.RenewAtUtc(Now, Now.AddMinutes(3)));
            Assert.AreEqual(Now, TokenLifetime.RenewAtUtc(Now, Now.AddSeconds(30)), "a token about to expire renews at once");
        }

        [TestMethod]
        public void AutomaticRenewalStartsWhenDueAndWaitsAfterAFailure()
        {
            DateTime renewAt = Now, expires = Now.AddMinutes(12);
            Assert.AreEqual(TokenLifetime.Action.None, TokenLifetime.Next(Now.AddSeconds(-1), renewAt, expires, DateTime.MinValue, true, true, 0));
            Assert.AreEqual(TokenLifetime.Action.Renew, TokenLifetime.Next(Now, renewAt, expires, DateTime.MinValue, true, true, 0));
            Assert.AreEqual(TokenLifetime.Action.None, TokenLifetime.Next(Now, renewAt, expires, Now.AddMinutes(1), true, true, 0));
            Assert.AreEqual(TokenLifetime.Action.None, TokenLifetime.Next(Now, null, null, DateTime.MinValue, true, true, 0), "unknown expiry: nothing to do");
        }

        [TestMethod]
        public void WithoutAPasswordTheUserIsAskedOnceBeforeAndOnceAfterExpiry()
        {
            DateTime renewAt = Now, expires = Now.AddMinutes(12);
            Assert.AreEqual(TokenLifetime.Action.Ask, TokenLifetime.Next(Now, renewAt, expires, DateTime.MinValue, false, true, 0));
            Assert.AreEqual(TokenLifetime.Action.None, TokenLifetime.Next(Now.AddMinutes(5), renewAt, expires, DateTime.MinValue, false, true, 1));
            Assert.AreEqual(TokenLifetime.Action.Ask, TokenLifetime.Next(expires, renewAt, expires, DateTime.MinValue, false, true, 1));
            Assert.AreEqual(TokenLifetime.Action.None, TokenLifetime.Next(expires.AddHours(1), renewAt, expires, DateTime.MinValue, false, true, 2));
            Assert.AreEqual(TokenLifetime.Action.None, TokenLifetime.Next(Now, renewAt, expires, DateTime.MinValue, false, false, 0), "no host to ask");
        }

        [TestMethod]
        public void TheUserNameIsReadFromTheToken()
        {
            Assert.AreEqual("becca", TokenLifetime.UserName(Jwt("{\"sub\":\"42\",\"preferred_username\":\"becca\"}")));
            Assert.AreEqual("42", TokenLifetime.UserName(Jwt("{\"sub\":\"42\"}")));
            Assert.IsNull(TokenLifetime.UserName("garbage"));
        }

        [TestMethod]
        public void TheAudienceIsReadAsOneValueOrAList()
        {
            Assert.AreEqual("Viking.Annotation", TokenLifetime.Audiences(Jwt("{\"aud\":\"Viking.Annotation\"}")));
            Assert.AreEqual("Viking.Annotation, RC1", TokenLifetime.Audiences(Jwt("{\"aud\":[\"Viking.Annotation\",\"RC1\"]}")));
            Assert.AreEqual("(none)", TokenLifetime.Audiences("garbage"));
        }
    }
}
