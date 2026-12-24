using AnnotationVizLib;
using Hamr.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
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

        static string WindowMessageOf(string text) => Assert.ThrowsException<ArgumentException>(() => StructureSearch.Parse(text)).Message;

        [TestMethod, Timeout(10000)]
        public void TheWindowRefusesAHugeRangeBeforeItIsBuilt() =>
            Assert.AreEqual("'1-99999999999' holds 99,999,999,999 structure IDs, and a range can hold at most 1,000. Hamr asks the volume for each one, so enter only those you need.",
                WindowMessageOf("1-99999999999"));

        [TestMethod]
        public void TheWindowTakesTheLongestRangeAndNotOneMore()
        {
            List<ulong> ids = StructureSearch.Parse($"5-{4 + MeshingOptions.MaxWindowRangeLength}").IDs;
            Assert.AreEqual(MeshingOptions.MaxWindowRangeLength, ids.Count);
            Assert.AreEqual((ulong)(4 + MeshingOptions.MaxWindowRangeLength), ids[^1]);
            StringAssert.Contains(WindowMessageOf($"5-{5 + MeshingOptions.MaxWindowRangeLength}"), "at most");
        }

        [TestMethod]
        public void TheCommandLineTakesALongerRange()
        {
            MeshingOptions options = new() { StructureIDParams = [$"1-{5 * MeshingOptions.MaxWindowRangeLength}"] };
            options.ProcessStrings();
            Assert.AreEqual(5 * MeshingOptions.MaxWindowRangeLength, options.StructureIDs.Count);
        }

        [TestMethod, Timeout(10000)]
        public void ARangeNoListCanHoldIsRefusedOnTheCommandLineToo() =>
            StringAssert.Contains(MessageOf($"0-{ulong.MaxValue}"), "18,446,744,073,709,551,616 structure IDs");

        /// <summary>A counter that runs to the end inclusive never passes the largest number.</summary>
        [TestMethod, Timeout(10000)]
        public void ARangeUpToTheLargestNumberEnds() =>
            CollectionAssert.AreEqual(new[] { ulong.MaxValue - 1, ulong.MaxValue }, MeshingOptions.InputParameterListToIDs($"{ulong.MaxValue - 1}-{ulong.MaxValue}"));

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

        /// <summary>Hamr used to mesh structure 180 of RC1 when the structure or the volume was missing, and said nothing.</summary>
        [TestMethod]
        public async System.Threading.Tasks.Task NothingStandsInForAMissingCellOrVolume()
        {
            foreach ((MeshingOptions options, string missing) in new[]
            {
                (new MeshingOptions { EndpointParam = "RPC1" }, "No structure"),
                (new MeshingOptions { EndpointParam = "RPC1", LocationIDs = { 274718 } }, "whole structures"),
                (new MeshingOptions { EndpointParam = "RC1", StructureIDs = { 180 }, LocationIDs = { 5730 } }, "whole structures"),
                (new MeshingOptions { StructureIDs = { 476 } }, "No volume"),
            })
            {
                StringAssert.Contains(Assert.ThrowsException<ArgumentException>(options.RequireCell).Message, missing);
                ArgumentException loading = await Assert.ThrowsExceptionAsync<ArgumentException>(() => StructureLoader.LoadAsync(options));
                StringAssert.Contains(loading.Message, missing);
            }
        }

        [DataTestMethod]
        [DataRow("RC1/OData")]
        [DataRow(@"C:\RC1")]
        [DataRow("websvc.codepharm.net:80/RC1/OData", DisplayName = "An address without http:// is not a server to reach")]
        public void AnAddressThatIsNotAWebAddressIsRefused(string typed) =>
            StringAssert.Contains(Assert.ThrowsException<ArgumentException>(() => new MeshingOptions { EndpointParam = typed }.EndpointUri).Message, "is not a volume Hamr knows");

        [TestMethod]
        public void AVolumeNameIsReadInAnyCaseAndAnUnknownOneStaysAnError()
        {
            Assert.AreEqual(new MeshingOptions { EndpointParam = "RC1" }.EndpointUri, new MeshingOptions { EndpointParam = " rc1 " }.EndpointUri);

            MeshingOptions unknown = new() { EndpointParam = "RC99", StructureIDs = { 180 } };
            for (int look = 1; look <= 2; look++)
                StringAssert.Contains(Assert.ThrowsException<ArgumentException>(() => unknown.EndpointUri).Message, "'RC99'", $"look {look}");
        }

        [DataTestMethod]
        [DataRow("50", 50)]
        [DataRow(" 12.5 ", 12.5)]
        [DataRow("-1", -1, DisplayName = "0 or less turns simplification off")]
        public void ALengthIsReadWithADecimalPoint(string text, double nm) =>
            Assert.AreEqual(nm, MeshingOptions.ParseNanometres(text, "Contour tolerance"));

        [DataTestMethod]
        [DataRow("12,5", "'12,5' is not a number", DisplayName = "A decimal comma is not a thousands separator")]
        [DataRow("", "is empty")]
        [DataRow("fine", "'fine' is not a number")]
        [DataRow("NaN", "'NaN' is not a number")]
        public void ALengthThatCannotBeReadNamesTheBox(string text, string expected)
        {
            string message = Assert.ThrowsException<ArgumentException>(() => MeshingOptions.ParseNanometres(text, "Contour tolerance")).Message;
            StringAssert.StartsWith(message, "Contour tolerance");
            StringAssert.Contains(message, expected);
        }

        [DataTestMethod]
        [DataRow("12.5", 12.5)]
        [DataRow("1200", 1200.0)]
        [DataRow("12,5", null, DisplayName = "A decimal comma is refused on the command line too")]
        public void TheCommandLineReadsLengthsWithADecimalPoint(string text, double? nm)
        {
            Hamr.HamrOptions options = (Hamr.Program.NewParser().ParseArguments<Hamr.HamrOptions>(["--contour-simplify-spacing-nm", text]) as CommandLine.Parsed<Hamr.HamrOptions>)?.Value;
            Assert.AreEqual(nm, options?.ContourSimplifySpacingNm);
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
