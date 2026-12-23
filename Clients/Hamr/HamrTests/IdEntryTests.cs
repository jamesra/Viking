using AnnotationVizLib;
using Hamr.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;

namespace HamrTests
{
    /// <summary>What a person typing IDs into Hamr is told when an entry is wrong or an ID is not in the volume.</summary>
    [TestClass]
    public class IdEntryTests
    {
        static string MessageOf(string text, string kind = "structure ID")
        {
            ArgumentException ex = Assert.ThrowsException<ArgumentException>(() => MeshingOptions.InputParameterListToIDs(text, kind));
            return ex.Message;
        }

        [TestMethod]
        public void NumbersAndRangesExpand()
        {
            CollectionAssert.AreEqual(new ulong[] { 180, 5, 6, 7 }, MeshingOptions.InputParameterListToIDs("180, 5-7").ToArray());
        }

        [TestMethod]
        public void EmptyTextGivesNoIDs() => Assert.AreEqual(0, MeshingOptions.InputParameterListToIDs("  ").Count);

        [TestMethod]
        public void LettersNameTheEntryAndSayWhatAnIDLooksLike()
        {
            Assert.AreEqual("'abc' is not a structure ID. Enter whole numbers such as 180, or a range such as 180-185.", MessageOf("abc"));
        }

        [TestMethod]
        public void MixedEntryNamesOnlyTheBadOne()
        {
            StringAssert.StartsWith(MessageOf("180, x12"), "'x12' is not a structure ID.");
        }

        [TestMethod]
        public void LocationIDsAreNotCalledStructureIDs()
        {
            StringAssert.StartsWith(MessageOf("abc", "location ID"), "'abc' is not a location ID.");
        }

        [TestMethod]
        public void NumberTooLargeIsExplained()
        {
            string tooBig = "99999999999999999999999";
            Assert.AreEqual($"'{tooBig}' is too large to be a structure ID. Enter whole numbers such as 180, or a range such as 180-185.", MessageOf(tooBig));
        }

        [TestMethod]
        public void BackwardsRangeIsReadAsTheSameRange()
        {
            CollectionAssert.AreEqual(new ulong[] { 10, 11, 12 }, MeshingOptions.InputParameterListToIDs("12-10").ToArray());
        }

        /// <summary>A synapse asked for together with its cell is loaded below the cell, not beside it.</summary>
        [TestMethod]
        public void AChildLoadedUnderItsParentCountsAsFound()
        {
            MorphologyGraph root = new(0, null), cell = new(180, null), synapse = new(181, null);
            cell.AddSubgraph(synapse);
            root.AddSubgraph(cell);
            Assert.AreEqual(0, StructureLookup.Missing([180, 181], StructureLookup.AllIDs(root)).Count());
        }

        [TestMethod]
        public void AFileOfIDsStillWorks()
        {
            string path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, "3\n8-9\n");
                CollectionAssert.AreEqual(new ulong[] { 3, 8, 9 }, MeshingOptions.InputParameterListToIDs(path).ToArray());
            }
            finally
            {
                File.Delete(path);
            }
        }

        [TestMethod]
        public void OneMissingIDIsNamed()
        {
            ulong[] missing = StructureLookup.Missing([180, 99999999], [180]).ToArray();
            CollectionAssert.AreEqual(new ulong[] { 99999999 }, missing);
            Assert.AreEqual("Structure 99999999 was not found in RC1, or has no annotations. Check the number and the volume.",
                StructureLookup.NotFoundMessage(missing, "RC1", anyFound: false));
        }

        [TestMethod]
        public void SeveralMissingIDsUseThePlural()
        {
            Assert.AreEqual("Structures 5, 7 were not found in RC1, or have no annotations. Check the numbers and the volume.",
                StructureLookup.NotFoundMessage([5, 7], "RC1", anyFound: false));
        }

        [TestMethod]
        public void MissingIDsAmongFoundOnesAreLeftOut()
        {
            Assert.AreEqual("Structure 7 was not found in RC1, or has no annotations. It is left out.", StructureLookup.NotFoundMessage([7], "RC1", anyFound: true));
            Assert.AreEqual("Structures 5, 7 were not found in RC1, or have no annotations. They are left out.", StructureLookup.NotFoundMessage([5, 7], "RC1", anyFound: true));
        }

        [TestMethod]
        public void AllPresentMeansNothingMissing()
        {
            Assert.AreEqual(0, StructureLookup.Missing([1, 2, 2], [2, 1, 9]).Count());
        }

        [TestMethod]
        public void RepeatedMissingIDIsReportedOnce()
        {
            CollectionAssert.AreEqual(new ulong[] { 4 }, StructureLookup.Missing([4, 4], []).ToArray());
        }
    }
}
