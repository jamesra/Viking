using System;
using System.Collections.Generic;
using Annotation.Identity;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ServiceTest
{
    /// <summary>
    /// After an Identity signing-certificate renewal a token names a key id the service has not cached: the service fetches
    /// Identity's keys again, at most once per interval. Validation failures go to the event log, rate limited per kind.
    /// </summary>
    [TestClass]
    public class IdentityKeyRefetchTests
    {
        private static readonly DateTime Now = new(2027, 1, 21, 12, 0, 0, DateTimeKind.Utc);
        private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

        [TestMethod]
        public void UnknownKidRefetchesWhenTheLastFetchIsOld()
        {
            Assert.IsTrue(JwtMessageInspector.ShouldRefetchKeys("new", ["old"], Now, DateTime.MinValue, Interval));
            Assert.IsTrue(JwtMessageInspector.ShouldRefetchKeys("new", ["old"], Now, Now - Interval, Interval));
        }

        [TestMethod]
        public void UnknownKidDoesNotRefetchWithinTheInterval()
        {
            Assert.IsFalse(JwtMessageInspector.ShouldRefetchKeys("new", ["old"], Now, Now - TimeSpan.FromMinutes(4), Interval));
        }

        [TestMethod]
        public void KnownOrMissingKidNeverRefetches()
        {
            Assert.IsFalse(JwtMessageInspector.ShouldRefetchKeys("old", ["old"], Now, DateTime.MinValue, Interval));
            Assert.IsFalse(JwtMessageInspector.ShouldRefetchKeys(null, ["old"], Now, DateTime.MinValue, Interval));
            Assert.IsFalse(JwtMessageInspector.ShouldRefetchKeys("", ["old"], Now, DateTime.MinValue, Interval));
        }

        [TestMethod]
        public void KidMatchIsCaseSensitive()
        {
            Assert.IsTrue(JwtMessageInspector.ShouldRefetchKeys("OLD", ["old"], Now, DateTime.MinValue, Interval));
        }

        [TestMethod]
        public void LogWritesOncePerIntervalAndCountsTheSkipped()
        {
            Dictionary<string, (DateTime LastUtc, int Skipped)> state = new();
            TimeSpan minute = TimeSpan.FromMinutes(1);

            Assert.IsTrue(IdentityLog.ShouldWrite(state, "RC1|key", Now, minute, out int skipped));
            Assert.AreEqual(0, skipped);
            Assert.IsFalse(IdentityLog.ShouldWrite(state, "RC1|key", Now.AddSeconds(10), minute, out _));
            Assert.IsFalse(IdentityLog.ShouldWrite(state, "RC1|key", Now.AddSeconds(20), minute, out _));
            Assert.IsTrue(IdentityLog.ShouldWrite(state, "RC2|key", Now.AddSeconds(20), minute, out _), "another volume or kind is separate");
            Assert.IsTrue(IdentityLog.ShouldWrite(state, "RC1|key", Now.AddMinutes(1), minute, out skipped));
            Assert.AreEqual(2, skipped);
        }
    }
}
