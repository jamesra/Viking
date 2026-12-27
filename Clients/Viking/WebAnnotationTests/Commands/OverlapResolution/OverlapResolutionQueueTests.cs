using Geometry;
using Microsoft.SqlServer.Types;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SqlGeometryUtils;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Viking.AnnotationServiceTypes.Interfaces;
using Viking.gRPC.SegmentationServiceTypes.V1;
using Viking.VolumeModel;
using WebAnnotation;
using WebAnnotation.UI.AutoPolygonize;
using WebAnnotation.UI.AutoPolygonize.OverlapResolution;
using WebAnnotation.UI.CellOverlap;
using WebAnnotation.UI.Commands.Segmentation;
using WebAnnotationModel;
using WebAnnotationTests.Tools;
using static WebAnnotationTests.Commands.OverlapResolution.OverlapShapes;

namespace WebAnnotationTests.Commands.OverlapResolution
{
    /// <summary>
    /// The settle queue with a fake segmenter (plan overlap-segmentation-resolution, "Flow", "Failure", "Write back"): a result
    /// is applied as one undo step for both cells, a stale result is dropped, every failure keeps the trim, and only
    /// same-type, unlocked, non-gold polygon neighbours are settled.
    /// </summary>
    [TestClass]
    public class OverlapResolutionQueueTests
    {
        private static readonly IVolumeToSectionTransform Identity = new ScaleTransform(1, Vector2.Zero);
        private const int Section = 5;

        /// <summary>Structures 10 and 11 are cells (type 1); 20 is a glial process (type 2); 13 is a child of 10.</summary>
        private static long? ParentOf(long id) => id == 13 ? 10 : null;

        private static long? TypeOf(long id) => id switch { 10 or 11 or 12 or 13 => 1, 20 => 2, _ => null };

        private sealed class FakeExclusions : IOverlapSettlingExclusions
        {
            public HashSet<long> Locked { get; } = [];

            public HashSet<long> Gold { get; } = [];

            public bool IsExcluded(long locationId, long structureId) => Locked.Contains(structureId) || Gold.Contains(locationId);
        }

        /// <summary>Answers each run with linear logits whose zero is at x = <see cref="Boundary"/>: A's run is high left of it.</summary>
        private sealed class FakeSegmenter : IOverlapSegmenter
        {
            public double Boundary { get; set; } = 85;

            public string? Failure { get; set; }

            public Action? DuringRun { get; set; }

            public List<OverlapRun> Runs { get; } = [];

            public Task<OverlapRunResult> SegmentAsync(OverlapRun run, CancellationToken cancellationToken)
            {
                Runs.Add(run);
                DuringRun?.Invoke();
                if (Failure is not null)
                    return Task.FromResult(OverlapRunResult.Failed(Failure));

                bool left = run.Foreground.Average(p => p.Centroid.X) < Boundary;
                const int originX = -300, top = 299, width = 200, height = 150, scale = 4;
                float[] values = new float[width * height];
                for (int j = 0; j < height; j++)
                {
                    for (int i = 0; i < width; i++)
                    {
                        double x = originX + (i * scale) + (scale / 2.0);
                        values[(j * width) + i] = (float)((left ? Boundary - x : x - Boundary) * 0.5);
                    }
                }

                return Task.FromResult(new OverlapRunResult([new SegmentLogits(values, width, height, scale, originX, top)], 1, null));
            }
        }

        private readonly List<LocationObj> store = [];
        private readonly List<string> statuses = [];
        private readonly List<(string Description, IReadOnlyList<(LocationObj Location, SqlGeometry OldShape, LocationType OldType)> Edited)> undos = [];
        private readonly FakeExclusions exclusions = new();
        private readonly FakeSegmenter segmenter = new();
        private bool saveSucceeds = true;
        private int saves;

        private Func<long, long?>? savedParents;
        private Func<long, string> savedNames;
        private Func<int, Rectangle, IEnumerable<LocationObj>> savedNearby;
        private Action<IWin32Window?, string> savedStatus;
        private Func<bool> savedEnabled;
        private Action<Action> savedPost;
        private Action<int, Action> savedPostLater;
        private Func<Func<Task>, Task> savedRunWork;
        private Func<long, LocationObj?> savedFind;
        private Func<long, long?> savedTypeOf;
        private IOverlapSettlingExclusions savedExclusions;
        private Func<IWin32Window?, IVolumeToSectionTransform, IReadOnlyList<LocationObj>, (IOverlapSegmenter, int)?> savedSegmenterFor;
        private Func<bool> savedSave;
        private Func<LocationObj, LocationObj?> savedCreate;
        private Action<string, IReadOnlyList<(LocationObj Location, SqlGeometry OldShape, LocationType OldType)>, IVolumeToSectionTransform, IReadOnlyList<LocationObj>> savedUndo;
        private Action<LocationObj> savedUpsert;

        [TestInitialize]
        public void SetUp()
        {
            OverlapResolutionQueue.ResetForTests();
            savedParents = OutlineOverlapClip.StructureParentLookup;
            savedNames = OutlineOverlapClip.StructureName;
            savedNearby = OutlineOverlapClip.NearbyLocations;
            savedStatus = OutlineOverlapClip.ShowStatus;
            savedEnabled = OverlapResolutionQueue.Enabled;
            savedPost = OverlapResolutionQueue.Post;
            savedPostLater = OverlapResolutionQueue.PostLater;
            savedRunWork = OverlapResolutionQueue.RunWork;
            savedFind = OverlapResolutionQueue.FindLocation;
            savedTypeOf = OverlapResolutionQueue.StructureTypeOf;
            savedExclusions = OverlapResolutionQueue.Exclusions;
            savedSegmenterFor = OverlapResolutionQueue.SegmenterFor;
            savedSave = OverlapResolutionQueue.Save;
            savedCreate = OverlapResolutionQueue.CreateLocation;
            savedUndo = OverlapResolutionQueue.PushUndo;
            savedUpsert = OverlapResolutionQueue.PushUpsert;

            OutlineOverlapClip.StructureParentLookup = ParentOf;
            OutlineOverlapClip.StructureName = id => $"Cell {id}";
            OutlineOverlapClip.NearbyLocations = (_, _) => store;
            OutlineOverlapClip.ShowStatus = (_, text) => statuses.Add(text);
            OverlapResolutionQueue.Enabled = () => true;
            OverlapResolutionQueue.Post = action => action();
            OverlapResolutionQueue.PostLater = (_, action) => action();
            OverlapResolutionQueue.RunWork = work => work();
            OverlapResolutionQueue.FindLocation = id => store.FirstOrDefault(location => location.ID == id);
            OverlapResolutionQueue.StructureTypeOf = TypeOf;
            OverlapResolutionQueue.Exclusions = exclusions;
            OverlapResolutionQueue.SegmenterFor = (_, _, _) => (segmenter, 1);
            OverlapResolutionQueue.Save = () => { saves++; return saveSucceeds; };
            OverlapResolutionQueue.CreateLocation = location => location;
            OverlapResolutionQueue.PushUndo = (description, edited, _, _) => undos.Add((description, edited));
            OverlapResolutionQueue.PushUpsert = _ => { };
        }

        [TestCleanup]
        public void TearDown()
        {
            OverlapResolutionQueue.ResetForTests();
            OutlineOverlapClip.StructureParentLookup = savedParents;
            OutlineOverlapClip.StructureName = savedNames;
            OutlineOverlapClip.NearbyLocations = savedNearby;
            OutlineOverlapClip.ShowStatus = savedStatus;
            OverlapResolutionQueue.Enabled = savedEnabled;
            OverlapResolutionQueue.Post = savedPost;
            OverlapResolutionQueue.PostLater = savedPostLater;
            OverlapResolutionQueue.RunWork = savedRunWork;
            OverlapResolutionQueue.FindLocation = savedFind;
            OverlapResolutionQueue.StructureTypeOf = savedTypeOf;
            OverlapResolutionQueue.Exclusions = savedExclusions;
            OverlapResolutionQueue.SegmenterFor = savedSegmenterFor;
            OverlapResolutionQueue.Save = savedSave;
            OverlapResolutionQueue.CreateLocation = savedCreate;
            OverlapResolutionQueue.PushUndo = savedUndo;
            OverlapResolutionQueue.PushUpsert = savedUpsert;
        }

        private static long nextId = 5000;

        private LocationObj Add(long structureId, Polygon shape, LocationType type = LocationType.POLYGON)
        {
            LocationObj location = new(new AnnotationService.Types.Location
            {
                ID = nextId++,
                ParentID = structureId,
                Section = Section,
                TypeCode = (short)type
            });
            location.SetShapeFromGeometryInSection(Identity, shape.ToSqlGeometry());
            store.Add(location);
            return location;
        }

        private static readonly Polygon DrawnA = Disc(0, 0, 100);
        private static readonly Polygon ShapeB = Disc(170, 0, 100);

        /// <summary>A drawn over B, trimmed as ClipBeforeSave leaves it, and enqueued.</summary>
        private (LocationObj A, LocationObj B) DrawOverlapAndEnqueue()
        {
            LocationObj b = Add(11, ShapeB);
            Polygon trimmed = DrawnA.ToSqlGeometry().STDifference(ShapeB.ToSqlGeometry()).ToPolygon();
            LocationObj a = Add(10, trimmed);
            OverlapResolutionQueue.Enqueue(a, 10, Identity, DrawnA, DrawnA, store, owner: null);
            return (a, b);
        }

        private static double OverlapArea(LocationObj a, LocationObj b) =>
            a.MosaicShape.STIntersection(b.MosaicShape).STArea().Value;

        [TestMethod]
        public void ASettledOverlapIsOneUndoStepForBothCells()
        {
            (LocationObj a, LocationObj b) = DrawOverlapAndEnqueue();
            SqlGeometry trimmedA = DrawnA.ToSqlGeometry().STDifference(ShapeB.ToSqlGeometry());
            SqlGeometry originalB = ShapeB.ToSqlGeometry();

            Assert.AreEqual(1, saves, string.Join("; ", statuses));
            Assert.AreEqual(1, undos.Count);
            StringAssert.StartsWith(undos[0].Description, OverlapResolutionQueue.UndoDescription);
            StringAssert.Contains(undos[0].Description, "Cell 11", "the undo step names B");
            CollectionAssert.AreEquivalent(new[] { a, b }, undos[0].Edited.Select(e => e.Location).ToArray());
            Assert.IsTrue(undos[0].Edited.Single(e => e.Location == a).OldShape.STEquals(trimmedA).IsTrue, "Ctrl+Z returns A to the trim");
            Assert.IsTrue(undos[0].Edited.Single(e => e.Location == b).OldShape.STEquals(originalB).IsTrue, "and B to its outline");

            Assert.IsTrue(OverlapArea(a, b) <= CellOverlapGeometry.MinRegionArea, "the settled cells do not overlap");
            Assert.IsTrue(a.MosaicShape.STArea().Value > trimmedA.STArea().Value + 500, "A took back the part of the overlap left of x = 85");
            Assert.IsTrue(b.MosaicShape.STArea().Value < originalB.STArea().Value - 500, "B gave it up");
            Assert.IsTrue(statuses.Last().Contains("settled"), statuses.Last());
        }

        [TestMethod]
        public void TheRunsSendCoresNotOutlinesAndNameNormalTiles()
        {
            DrawOverlapAndEnqueue();

            Assert.AreEqual(2, segmenter.Runs.Count, "two runs, A's and B's");
            Polygon overlap = OverlapCrop.Parts(DrawnA, ShapeB).Single();
            SqlGeometry clear = overlap.ToSqlGeometry().STBuffer(OverlapSettleRule.SeedMarginPixels - OverlapCrop.LogitPixels);
            foreach (OverlapRun run in segmenter.Runs)
            {
                foreach (Polygon seed in run.Foreground.Concat(run.Background))
                {
                    Assert.IsTrue(seed.Area < DrawnA.Area - overlap.Area, "a seed, not a whole outline");
                    Assert.IsTrue(seed.ToSqlGeometry().STIntersection(clear).STArea().Value < 1, "no seed reaches the overlap's margin");
                }

                CollectionAssert.AreEquivalent(OverlapCrop.Tiles(OverlapCrop.Plan(DrawnA, ShapeB, overlap, 1).Crop, 1), run.Tiles(1).ToList());
                CollectionAssert.AreEquivalent(new long[] { 10, 11 }, run.ExcludeStructureIds.ToArray());
            }

            Assert.AreNotEqual(segmenter.Runs[0].RequestId, segmenter.Runs[1].RequestId, "a fresh request id per run");
        }

        [TestMethod]
        public void ThePromptHasTheCoresAndThirdPartiesButNeitherCell()
        {
            LocationObj a = Add(10, DrawnA);
            LocationObj b = Add(11, ShapeB);
            LocationObj child = Add(13, Disc(-20, 0, 10));
            LocationObj thirdParty = Add(12, Disc(85, 150, 30));
            OverlapRun run = new([Disc(-40, 0, 30)], [new Vector2(-40, 0)], [Disc(210, 0, 30)], ds => [new TileCell(0, 0)], [10, 11], 1);

            (List<SegmentationSeed> seeds, SegmentationBackgroundShapes background) = OverlapPrompt.Build(run, [a, b, child, thirdParty], Identity, ParentOf);
            SegmentationViewportSession.StartMessage start = SegmentationViewportSession.BuildStart(
                new SegmentationViewportSession.TileSignature("Test", Section, "TEM", "|", 1, Viking.gRPC.Geometry.V1.CoordinateSpace.Volume),
                run.Tiles(1), null, null, seeds, background, new HashSet<int>(), pointRadiusPixels: 0, maskTileScale: 1);

            Assert.AreEqual(1, start.Request.ForegroundFeature.Shapes.Count, "the foreground is A's core");
            Assert.AreEqual(2, start.Request.BackgroundFeature.Shapes.Count, "B's core and the third party; not A, B or A's child");
            Assert.AreEqual(1, start.Request.Tiles.Count);
            Assert.AreEqual(0, start.Request.Tiles[0].Row);
        }

        [TestMethod]
        public void AResultForACellThatChangedIsDropped()
        {
            LocationObj? b = null;
            segmenter.DuringRun = () => b?.SetShapeFromGeometryInSection(Identity, Disc(175, 0, 100).ToSqlGeometry());
            LocationObj bAdded = Add(11, ShapeB);
            b = bAdded;
            Polygon trimmed = DrawnA.ToSqlGeometry().STDifference(ShapeB.ToSqlGeometry()).ToPolygon();
            LocationObj a = Add(10, trimmed);
            SqlGeometry trimmedShape = a.MosaicShape;

            OverlapResolutionQueue.Enqueue(a, 10, Identity, DrawnA, DrawnA, store, owner: null);

            Assert.AreEqual(0, saves);
            Assert.AreEqual(0, undos.Count);
            Assert.AreSame(trimmedShape, a.MosaicShape, "A keeps its trim");
        }

        [TestMethod]
        public void EveryFailureKeepsTheTrim()
        {
            segmenter.Failure = "the segmentation server did not answer";
            (LocationObj a, LocationObj b) = DrawOverlapAndEnqueue();
            Assert.AreEqual(0, saves);
            StringAssert.Contains(statuses.Last(), "kept as trimmed");
            StringAssert.Contains(statuses.Last(), "did not answer");

            OverlapResolutionQueue.ResetForTests();
            store.Clear();
            statuses.Clear();
            segmenter.Failure = null;
            saveSucceeds = false;
            (a, b) = DrawOverlapAndEnqueue();
            Polygon trimmed = DrawnA.ToSqlGeometry().STDifference(ShapeB.ToSqlGeometry()).ToPolygon();
            Assert.AreEqual(1, saves);
            Assert.AreEqual(0, undos.Count);
            Assert.IsTrue(a.MosaicShape.STEquals(trimmed.ToSqlGeometry()).IsTrue, "a failed save puts A's trim back");
            Assert.IsTrue(b.MosaicShape.STEquals(ShapeB.ToSqlGeometry()).IsTrue, "and B as it was");

            OverlapResolutionQueue.ResetForTests();
            store.Clear();
            saves = 0;
            saveSucceeds = true;
            OverlapResolutionQueue.SegmenterFor = (_, _, _) => null;
            DrawOverlapAndEnqueue();
            Assert.AreEqual(0, saves);
            StringAssert.Contains(statuses.Last(), "no segmentation server");
        }

        [TestMethod]
        public void OnlySameTypeUnlockedNonGoldPolygonNeighboursAreSettled()
        {
            LocationObj a = Add(10, DrawnA);
            LocationObj circle = Add(11, Disc(170, 0, 100), LocationType.CIRCLE);
            LocationObj glia = Add(20, Disc(-170, 0, 100));
            LocationObj locked = Add(11, Disc(0, 170, 100));
            LocationObj gold = Add(12, Disc(0, -170, 100));
            LocationObj child = Add(13, Disc(20, 20, 30));
            LocationObj cell = Add(12, Disc(100, 100, 60));
            exclusions.Locked.Add(11);
            exclusions.Gold.Add(gold.ID);

            List<LocationObj> neighbours = OverlapResolutionQueue.SelectNeighbours(a, 10, DrawnA, store, Identity);

            CollectionAssert.AreEqual(new[] { cell }, neighbours, "circle, other type, locked, gold and child neighbours keep the trim");
        }

        [TestMethod]
        public void NothingIsQueuedWhenTheSettingIsOff()
        {
            OverlapResolutionQueue.Enabled = () => false;

            DrawOverlapAndEnqueue();

            Assert.AreEqual(0, segmenter.Runs.Count);
            Assert.AreEqual(0, saves);
        }

        [TestMethod]
        public void ALockOnAnAncestorLocksTheStructure()
        {
            Func<long, StructureObj?> saved = StructureLockPolicy.FindStructure;
            try
            {
                StructureObj parent = Structure(1, null, "Lock");
                StructureObj child = Structure(2, 1, null);
                StructureObj other = Structure(3, null, "Questionable");
                StructureLockPolicy.FindStructure = id => id switch { 1 => parent, 2 => child, 3 => other, _ => null };

                Assert.IsTrue(StructureLockPolicy.IsLocked(1));
                Assert.IsTrue(StructureLockPolicy.IsLocked(2), "the lock is recursive");
                Assert.IsFalse(StructureLockPolicy.IsLocked(3));
                Assert.IsFalse(StructureLockPolicy.IsLocked(99));
            }
            finally
            {
                StructureLockPolicy.FindStructure = saved;
            }
        }

        private static StructureObj Structure(long id, long? parent, string? tag)
        {
            StructureObj structure = new(new AnnotationService.Types.Structure { ID = id, ParentID = parent, TypeID = 1 });
            if (tag is not null)
                structure.Attributes = [new ObjAttribute(tag, tag == "Lock" ? "Owner" : "")];
            return structure;
        }
    }
}
