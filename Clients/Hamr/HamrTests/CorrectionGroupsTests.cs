using AnnotationVizLib;
using Hamr.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;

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

        /// <summary>In RC1 the correction has nothing for sections 100 and 120.</summary>
        [TestMethod]
        public void SectionsTheCorrectionDoesNotReachAreNamed()
        {
            MorphologyGraph root = new(0, StopTests.Process(1).scale);
            root.AddSubgraph(StopTests.Process(5));

            Assert.AreEqual("", MorphologyRegistration.DescribeUncovered(root, new HashSet<ulong> { 1, 2, 3, 4, 5 }));
            Assert.AreEqual(". Not corrected: 1 of 5 annotations of the cell, on section 3", MorphologyRegistration.DescribeUncovered(root, new HashSet<ulong> { 1, 2, 4, 5 }));
            Assert.AreEqual(". Not corrected: 2 of 5 annotations of the cell, on sections 2, 4", MorphologyRegistration.DescribeUncovered(root, new HashSet<ulong> { 1, 3, 5 }));
        }
    }
}
