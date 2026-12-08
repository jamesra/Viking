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

        [TestInitialize]
        public void SetUp()
        {
            savedParents = OutlineOverlapClip.StructureParentLookup;
            savedNames = OutlineOverlapClip.StructureName;
            savedNearby = OutlineOverlapClip.NearbyLocations;
            savedAsk = OutlineOverlapClip.AskYesNo;
            savedWarning = WebAnnotation.LocationActions.ShowWarning;
            savedStatus = OutlineOverlapClip.ShowStatus;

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
