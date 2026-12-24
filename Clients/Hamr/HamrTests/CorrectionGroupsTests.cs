using Hamr.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;

namespace HamrTests
{
    /// <summary>Which published correction belongs to a volume's stored positions.</summary>
    [TestClass]
    public class CorrectionGroupsTests
    {
        /// <summary>RC1 on 2026-12-23: grid16 is left over from its earlier alignment and covers more sections.</summary>
        [TestMethod]
        public void TheSetBuiltLastIsTheVolumesOwn()
        {
            CorrectionGroup old = new("grid16", 342, new DateTime(2026, 11, 15)), current = new("SliceToVolume1", 338, new DateTime(2026, 12, 23));
            Assert.AreEqual(current, CorrectionGroups.Choose([old, current]).Default);
            Assert.AreEqual(current, CorrectionGroups.Choose([current, old]).Default);
        }

        [TestMethod]
        public void NothingPublishedGivesNoDefault() => Assert.IsNull(CorrectionGroups.Choose([]).Default);
    }
}
