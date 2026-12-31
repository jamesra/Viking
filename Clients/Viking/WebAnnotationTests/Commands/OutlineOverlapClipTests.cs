using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SqlGeometryUtils;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using Viking.AnnotationServiceTypes.Interfaces;
using Viking.VolumeModel;
using WebAnnotation.UI.AutoPolygonize;
using WebAnnotation.UI.AutoPolygonize.OverlapResolution;
using WebAnnotationModel;
using WebAnnotationTests.Tools;

namespace WebAnnotationTests.Commands
{
    /// <summary>
    /// Pen, move and contour edits are clipped against every other unrelated structure, as proposals are (review q001009 and
    /// q001160, James, 2026-12-07):
    /// <see cref="OutlineOverlapClip"/>. A whole-outline move that would be clipped asks first; a clip that leaves nothing refuses.
    /// </summary>
    [TestClass]
    public class OutlineOverlapClipTests
    {
        private static readonly IVolumeToSectionTransform Identity = new ScaleTransform(1, Vector2.Zero);

        private const int Section = 5;

        /// <summary>10, 11 and 12 are cells, 20 is a glial process, 13 is a child of cell 10.</summary>
        private static long? ParentOf(long id) => id == 13 ? 10 : null;

        private Func<long, long?>? savedParents;
        private Func<long, string> savedNames;
        private Func<int, Rectangle, IEnumerable<LocationObj>> savedNearby;
        private Func<IWin32Window?, string, string, bool> savedAsk;
        private Action<IWin32Window, string, string> savedWarning;
        private Action<IWin32Window?, string> savedStatus;
        private readonly List<string> warnings = [];
        private readonly List<string> statuses = [];
        private readonly List<string> questions = [];
        private bool answer;
        private List<LocationObj> nearby = [];
        private bool settle;
        private readonly List<Action> posted = [];
        private Func<bool> savedSettleEnabled;
        private Func<long, long?> savedTypeOf;
        private Action<Action> savedPost;
        private IOverlapSettlingExclusions savedExclusions;

        private sealed class NoExclusions : IOverlapSettlingExclusions
        {
            public bool IsExcluded(long locationId, long structureId) => false;
        }

        [TestInitialize]
        public void SetUp()
        {
            savedParents = OutlineOverlapClip.StructureParentLookup;
            savedNames = OutlineOverlapClip.StructureName;
            savedNearby = OutlineOverlapClip.NearbyLocations;
            savedAsk = OutlineOverlapClip.AskYesNo;
            savedWarning = WebAnnotation.LocationActions.ShowWarning;
            savedStatus = OutlineOverlapClip.ShowStatus;
            savedSettleEnabled = OverlapResolutionQueue.Enabled;
            savedTypeOf = OverlapResolutionQueue.StructureTypeOf;
            savedPost = OverlapResolutionQueue.Post;
            savedExclusions = OverlapResolutionQueue.Exclusions;
            OverlapResolutionQueue.ResetForTests();
            OverlapResolutionQueue.Enabled = () => settle;
            OverlapResolutionQueue.StructureTypeOf = id => id == 20 ? 2 : 1;
            OverlapResolutionQueue.Post = posted.Add;
            OverlapResolutionQueue.Exclusions = new NoExclusions();

            OutlineOverlapClip.ShowStatus = (_, text) => statuses.Add(text);
            OutlineOverlapClip.StructureParentLookup = ParentOf;
            OutlineOverlapClip.StructureName = id => $"Structure {id}";
            OutlineOverlapClip.NearbyLocations = (_, _) => nearby;
            OutlineOverlapClip.AskYesNo = (_, text, _) => { questions.Add(text); return answer; };
            WebAnnotation.LocationActions.ShowWarning = (_, text, _) => warnings.Add(text);
        }

        [TestCleanup]
        public void TearDown()
        {
            OutlineOverlapClip.StructureParentLookup = savedParents;
            OutlineOverlapClip.StructureName = savedNames;
            OutlineOverlapClip.NearbyLocations = savedNearby;
            OutlineOverlapClip.AskYesNo = savedAsk;
            WebAnnotation.LocationActions.ShowWarning = savedWarning;
            OutlineOverlapClip.ShowStatus = savedStatus;
            OverlapResolutionQueue.ResetForTests();
            OverlapResolutionQueue.Enabled = savedSettleEnabled;
            OverlapResolutionQueue.StructureTypeOf = savedTypeOf;
            OverlapResolutionQueue.Post = savedPost;
            OverlapResolutionQueue.Exclusions = savedExclusions;
            WebAnnotation.UndoManager.DropUnclaimed();
        }

        private static Polygon Square(double left, double bottom, double size) =>
            new([
                new Vector2(left, bottom),
                new Vector2(left + size, bottom),
                new Vector2(left + size, bottom + size),
                new Vector2(left, bottom + size),
                new Vector2(left, bottom)
            ]);

        private static long nextLocationId = 1000;

        private static LocationObj Outline(long structureId, Polygon square)
        {
            LocationObj location = new(new AnnotationService.Types.Location
            {
                ID = nextLocationId++,
                ParentID = structureId,
                Section = Section,
                TypeCode = (short)LocationType.POLYGON
            });
            location.SetShapeFromGeometryInSection(Identity, square.ToSqlGeometry());
            return location;
        }

        private static LocationObj CircleOf(long structureId, Vector2 center, double radius)
        {
            LocationObj location = new(new AnnotationService.Types.Location
            {
                ID = nextLocationId++,
                ParentID = structureId,
                Section = Section,
                TypeCode = (short)LocationType.CIRCLE
            });
            Assert.IsTrue(WebAnnotation.LocationActions.UpdateCircleLocationFromMosaicNoSaveCallback(location, Identity, center, radius));
            return location;
        }

        [TestMethod]
        public void ACircleWhoseCentreIsOutsideTheOutlineShrinksInsteadOfTrimmingIt()
        {
            // Review q002621 (James, 2026-12-31): the circle gives way; its centre stays and its radius becomes its distance to the outline.
            LocationObj circle = CircleOf(11, new Vector2(130, 50), 50);
            nearby = [circle];
            LocationObj edited = Outline(10, Square(0, 0, 100));

            Assert.IsTrue(OutlineOverlapClip.ClipBeforeSave(edited, Identity, Square(0, 0, 40).ToSqlGeometry(), LocationType.POLYGON, null));

            Assert.AreEqual(10000, edited.MosaicShape.STArea().Value, 1, "the outline is saved as drawn");
            Assert.AreEqual(30, circle.Radius, 1e-6, "130 - 100: the circle just clears the outline");
            Assert.AreEqual(130, circle.Position.X, 1e-6, "the centre stays");
            Assert.AreEqual(1, posted.Count, "the shrunk circle is saved after the edit");
            StringAssert.Contains(statuses.Single(), "Structure 11");
        }

        [TestMethod]
        public void ACircleWhoseCentreIsInsideTheOutlineStillTrimsIt()
        {
            LocationObj circle = CircleOf(11, new Vector2(90, 50), 20);
            nearby = [circle];
            LocationObj edited = Outline(10, Square(0, 0, 100));

            Assert.IsTrue(OutlineOverlapClip.ClipBeforeSave(edited, Identity, Square(0, 0, 40).ToSqlGeometry(), LocationType.POLYGON, null));

            Assert.AreEqual(20, circle.Radius, 1e-6, "the circle keeps its size");
            Assert.IsTrue(edited.MosaicShape.STArea().Value < 10000 - 600, "the outline is cut around the disk");
        }

        [TestMethod]
        public void ADeclinedMoveGivesAShrunkCircleItsSizeBack()
        {
            LocationObj circle = CircleOf(11, new Vector2(130, 50), 50);
            nearby = [circle, Outline(12, Square(-50, 0, 60))];
            answer = false;

            Assert.IsFalse(OutlineOverlapClip.ClipBeforeSave(Outline(10, Square(0, 0, 100)), Identity, Square(-200, 0, 100).ToSqlGeometry(),
                LocationType.POLYGON, null, wholeOutlineMove: true));

            Assert.AreEqual(50, circle.Radius, 1e-6);
            Assert.AreEqual(0, posted.Count);
        }

        [TestMethod]
        public void EveryUnrelatedStructureClips()
        {
            Assert.IsTrue(OutlineOverlapClip.IsOtherUnrelatedStructure(11, 10, ParentOf), "another cell");
            Assert.IsTrue(OutlineOverlapClip.IsOtherUnrelatedStructure(20, 10, ParentOf), "a structure of another type");
            Assert.IsFalse(OutlineOverlapClip.IsOtherUnrelatedStructure(10, 10, ParentOf), "the same structure");
            Assert.IsFalse(OutlineOverlapClip.IsOtherUnrelatedStructure(13, 10, ParentOf), "a child structure");
            Assert.IsFalse(OutlineOverlapClip.IsOtherUnrelatedStructure(null, 10, ParentOf), "no structure");
        }

        [TestMethod]
        public void ClipCutsOffTheOverlapWithAnyOtherStructureButNotAChild()
        {
            LocationObj otherCell = Outline(11, Square(50, 0, 100));
            LocationObj glia = Outline(20, Square(-50, 0, 60));
            LocationObj child = Outline(13, Square(20, 20, 20));

            OutlineOverlapClip.ClipResult result = OutlineOverlapClip.ClipVolume(Square(0, 0, 100), 10, [otherCell, glia, child], Identity,
                Section, [], ParentOf);

            Assert.IsTrue(result.Clipped);
            Assert.IsNotNull(result.Volume);
            CollectionAssert.AreEquivalent(new long[] { 11, 20 }, result.OverlappedStructureIds.ToArray());
            Assert.AreEqual(10000 - 5000 - 600, result.Volume.Area, 1, "the parts under the other cell and the glia are cut off; the child does not clip");
        }

        [TestMethod]
        public void NothingOverlappingLeavesTheOutlineAsDrawn()
        {
            Polygon drawn = Square(0, 0, 100);

            OutlineOverlapClip.ClipResult result = OutlineOverlapClip.ClipVolume(drawn, 10, [Outline(11, Square(500, 0, 100))], Identity,
                Section, [], ParentOf);

            Assert.IsFalse(result.Clipped);
            Assert.AreSame(drawn, result.Volume);
            Assert.AreEqual(OutlineOverlapClip.ClipDecision.SaveAsDrawn, OutlineOverlapClip.Decide(result, wholeOutlineMove: true));
        }

        [TestMethod]
        public void DecisionsForEdits()
        {
            OutlineOverlapClip.ClipResult clipped = new(Square(0, 0, 10), true, [11]);
            OutlineOverlapClip.ClipResult covered = new(null, true, [11]);

            Assert.AreEqual(OutlineOverlapClip.ClipDecision.SaveClipped, OutlineOverlapClip.Decide(clipped, wholeOutlineMove: false), "pen and vertex edits clip silently");
            Assert.AreEqual(OutlineOverlapClip.ClipDecision.AskThenSaveClipped, OutlineOverlapClip.Decide(clipped, wholeOutlineMove: true), "a move asks first");
            Assert.AreEqual(OutlineOverlapClip.ClipDecision.Refuse, OutlineOverlapClip.Decide(covered, wholeOutlineMove: false));
            Assert.AreEqual(OutlineOverlapClip.ClipDecision.Refuse, OutlineOverlapClip.Decide(covered, wholeOutlineMove: true));
        }

        [TestMethod]
        public void PenEditIsClippedWithoutAsking()
        {
            nearby = [Outline(11, Square(50, 0, 100))];
            LocationObj edited = Outline(10, Square(0, 0, 100));

            Assert.IsTrue(OutlineOverlapClip.ClipBeforeSave(edited, Identity, Square(0, 0, 40).ToSqlGeometry(), LocationType.POLYGON, null));

            Assert.AreEqual(0, questions.Count);
            Assert.AreEqual(5000, edited.MosaicShape.STArea().Value, 1);
            Assert.AreEqual(1, statuses.Count, "a silent clip says why the edge stops short");
            StringAssert.Contains(statuses[0], "Structure 11");
        }

        [TestMethod]
        public void AClipAgainstASameTypeNeighbourQueuesASettleWhenSettlingIsOn()
        {
            settle = true;
            nearby = [Outline(11, Square(50, 0, 100)), Outline(20, Square(-50, 0, 60))];
            LocationObj edited = Outline(10, Square(0, 0, 100));

            Assert.IsTrue(OutlineOverlapClip.ClipBeforeSave(edited, Identity, Square(0, 0, 40).ToSqlGeometry(), LocationType.POLYGON, null));

            Assert.AreEqual(1, posted.Count, "one settle, queued to start after the save");
        }

        [TestMethod]
        public void NoSettleIsQueuedForADeclinedMoveOrAnotherType()
        {
            settle = true;
            nearby = [Outline(11, Square(50, 0, 100))];
            answer = false;
            Assert.IsFalse(OutlineOverlapClip.ClipBeforeSave(Outline(10, Square(0, 0, 100)), Identity, Square(-200, 0, 100).ToSqlGeometry(),
                LocationType.POLYGON, null, wholeOutlineMove: true));

            nearby = [Outline(20, Square(50, 0, 100))];
            Assert.IsTrue(OutlineOverlapClip.ClipBeforeSave(Outline(10, Square(0, 0, 100)), Identity, Square(0, 0, 40).ToSqlGeometry(), LocationType.POLYGON, null));

            Assert.AreEqual(0, posted.Count);
        }

        [TestMethod]
        public void MoveThatWouldBeClippedAsksAndNoKeepsTheOldShape()
        {
            nearby = [Outline(11, Square(50, 0, 100))];
            LocationObj moved = Outline(10, Square(0, 0, 100));
            answer = false;

            Assert.IsFalse(OutlineOverlapClip.ClipBeforeSave(moved, Identity, Square(-200, 0, 100).ToSqlGeometry(), LocationType.POLYGON, null, wholeOutlineMove: true));

            Assert.AreEqual(1, questions.Count);
            StringAssert.Contains(questions[0], "Structure 11");
            Assert.AreEqual(-200, moved.MosaicShape.STEnvelope().STPointN(1).STX.Value, 1e-9, "No puts the outline back where it was");
        }

        [TestMethod]
        public void MoveThatWouldBeClippedAsksAndYesSavesTheClippedShape()
        {
            nearby = [Outline(11, Square(50, 0, 100))];
            LocationObj moved = Outline(10, Square(0, 0, 100));
            answer = true;

            Assert.IsTrue(OutlineOverlapClip.ClipBeforeSave(moved, Identity, Square(-200, 0, 100).ToSqlGeometry(), LocationType.POLYGON, null, wholeOutlineMove: true));

            Assert.AreEqual(1, questions.Count);
            Assert.AreEqual(5000, moved.MosaicShape.STArea().Value, 1);
            Assert.AreEqual(0, statuses.Count, "the question already explained the clip");
        }

        [TestMethod]
        public void AnOutlineCoveredByAnotherCellIsRefused()
        {
            nearby = [Outline(11, Square(-10, -10, 200))];
            LocationObj edited = Outline(10, Square(0, 0, 100));

            Assert.IsFalse(OutlineOverlapClip.ClipBeforeSave(edited, Identity, Square(300, 0, 50).ToSqlGeometry(), LocationType.POLYGON, null));

            Assert.AreEqual(1, warnings.Count);
            StringAssert.Contains(warnings[0], "Structure 11");
            Assert.AreEqual(2500, edited.MosaicShape.STArea().Value, 1, "the location keeps its previous shape");
        }

        /// <summary>
        /// Mapping a clipped outline to the section brought two of its points, a thousandth of a pixel apart, within the
        /// tolerance the polygon constructor refuses; the Try mapping threw "Exterior polygon ring must be valid" out of the
        /// edit (Slack, Becca, Test 1.2.161). The mapping now cleans the ring and never throws.
        /// </summary>
        [TestMethod]
        public void MappingARingWhosePointsMergeInTheSectionDoesNotThrow()
        {
            IVolumeToSectionTransform halve = new ScaleTransform(2, Vector2.Zero); // section -> volume doubles, volume -> section halves
            Polygon volume = new([new Vector2(0, 0), new Vector2(100, 0), new Vector2(100.0015, 0.0001), new Vector2(100, 100), new Vector2(0, 100), new Vector2(0, 0)]);

            Assert.IsTrue(LocationVolumeGeometry.TryMapPolygonToMosaic(volume, halve, out Polygon? mosaic, out string? failure), failure);
            Assert.AreEqual(2500, mosaic!.Area, 0.01);
        }

        /// <summary>
        /// The same through the clip: a neighbour whose edge cuts the outline's bottom edge 0.0015 volume pixels from its
        /// corner leaves two clipped vertices that merge once mapped to the section. The edit is clipped and saved.
        /// </summary>
        [TestMethod]
        public void AClipWhoseVerticesMergeInTheSectionIsSaved()
        {
            IVolumeToSectionTransform doubled = new ScaleTransform(2, Vector2.Zero);
            nearby = [Outline(11, new Polygon([new Vector2(0.00075, -10), new Vector2(50, -10), new Vector2(50, 10), new Vector2(0.00075, 10), new Vector2(0.00075, -10)]))];
            LocationObj edited = Outline(10, Square(0, 0, 100));

            Assert.IsTrue(OutlineOverlapClip.ClipBeforeSave(edited, doubled, Square(0, 0, 40).ToSqlGeometry(), LocationType.POLYGON, null));

            Assert.AreEqual(0, warnings.Count, string.Join("; ", warnings));
            Assert.AreEqual(10000 - 500, edited.MosaicShape.STArea().Value, 1, "the part under the neighbour is cut off");
        }

        /// <summary>When the clipped outline cannot be saved, the edit is saved as drawn and the status line says why.</summary>
        [TestMethod]
        public void AClipThatCannotBeSavedKeepsTheEditUnclipped()
        {
            nearby = [Outline(11, Square(50, 0, 100))];
            LocationObj edited = Outline(10, Square(0, 0, 100));
            IVolumeToSectionTransform mapsNearTheOrigin = new ClippedTransform(Identity, new Rectangle(-1000, 1000, -1000, 1000));
            // A trimmed outline the section's transform does not reach stands for any trimmed outline that cannot be stored.
            OutlineOverlapClip.ClipResultForTests = _ => new OutlineOverlapClip.ClipResult(Square(5000, 5000, 10), true, [11]);
            try
            {
                Assert.IsTrue(OutlineOverlapClip.ClipBeforeSave(edited, mapsNearTheOrigin, Square(0, 0, 40).ToSqlGeometry(), LocationType.POLYGON, null));
            }
            finally
            {
                OutlineOverlapClip.ClipResultForTests = null;
            }

            Assert.AreEqual(10000, edited.MosaicShape.STArea().Value, 1, "the edit is kept as drawn");
            Assert.AreEqual(0, warnings.Count, string.Join("; ", warnings));
            Assert.AreEqual(1, statuses.Count);
            StringAssert.Contains(statuses[0], "not trimmed");
            StringAssert.Contains(statuses[0], "Structure 11");
        }

        /// <summary>Every pen, move and contour save path calls the clip before it saves.</summary>
        [TestMethod]
        public void PenMoveAndContourPathsClipBeforeSaving()
        {
            foreach (string file in new[]
            {
                @"View\LocationActions.cs",
                @"UI\Actions\ChangeContourAction.cs",
                @"UI\Actions\ChangeTypeAction.cs",
                @"UI\Actions\CreateStructureAction.cs",
                @"UI\Actions\CreateNewLinkedLocation.cs",
                @"UI\AnnotationOverlay.cs",              // shape keys (SaveReshape)
                @"ViewModel\LocationShapeUpdate.cs",     // Convert/Segment to Polygon, Resegment (undoDescription set)
            })
            {
                StringAssert.Contains(File.ReadAllText(SourceFile(file)), "OutlineOverlapClip.ClipBeforeSave(", file);
            }

            string actions = File.ReadAllText(SourceFile(@"View\LocationActions.cs"));
            StringAssert.Contains(actions, "wholeOutlineMove: true", "the polygon move asks first");

            string viewModel = File.ReadAllText(SourceFile(@"ViewModel\Location_ViewModelBase.cs"));
            StringAssert.Contains(viewModel, "ApplyVolumePolygon(modelObj, volume_poly, parent, undoDescription: undoDescription)",
                "the context-menu polygon conversions clip and record an undo step");
        }

        private static string SourceFile(string name, [CallerFilePath] string thisSourceFile = "") =>
            System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(thisSourceFile) ?? "", @"..\..\WebAnnotation", name));
    }
}
