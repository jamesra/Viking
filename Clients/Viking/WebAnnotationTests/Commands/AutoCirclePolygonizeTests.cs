using Geometry;
using Geometry.Meshing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SqlGeometryUtils;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Viking.AnnotationServiceTypes.Interfaces;
using Viking.VolumeModel;
using WebAnnotation;
using WebAnnotation.UI.AutoPolygonize;
using WebAnnotation.UI.Commands.Segmentation;
using WebAnnotationModel;
using WebAnnotationTests.Tools;

namespace WebAnnotationTests.Commands
{
    [TestClass]
    public class AutoCirclePolygonizeTests
    {
        /// <summary>Volume space is mosaic space: the saved polygons below are drawn where their mosaic shapes are.</summary>
        private static readonly IVolumeToSectionTransform Identity = new ScaleTransform(1, Vector2.Zero);

        [TestMethod]
        public void InsetBoundsShrinksFivePercentOnEachEdge()
        {
            Rectangle view = new(0, 100, 0, 200);
            Rectangle inset = AutoPolygonizeSelection.InsetBounds(view);

            Assert.AreEqual(5, inset.Left, 1e-6);
            Assert.AreEqual(95, inset.Right, 1e-6);
            Assert.AreEqual(10, inset.Bottom, 1e-6);
            Assert.AreEqual(190, inset.Top, 1e-6);
        }

        [TestMethod]
        public void CircleCenterInsideInsetIsEligible()
        {
            Rectangle inset = AutoPolygonizeSelection.InsetBounds(new Rectangle(0, 100, 0, 100));
            Assert.IsTrue(AutoPolygonizeSelection.IsEligibleCircle(LocationType.CIRCLE, new Vector2(50, 50), inset));
        }

        [TestMethod]
        public void CircleCenterInMarginIsNotEligible()
        {
            Rectangle inset = AutoPolygonizeSelection.InsetBounds(new Rectangle(0, 100, 0, 100));
            Assert.IsFalse(AutoPolygonizeSelection.IsEligibleCircle(LocationType.CIRCLE, new Vector2(2, 50), inset));
        }

        /// <summary>Only cells are auto-polygonized; a child structure such as a caveola (type 247) inside a Muller cell keeps its circle.</summary>
        [TestMethod]
        public void OnlyCellsAreAutoPolygonized()
        {
            Assert.IsTrue(AutoPolygonizeSelection.IsCell(new StructureObj(new AnnotationService.Types.Structure { ID = 1, TypeID = 1 })), "a cell");
            Assert.IsFalse(AutoPolygonizeSelection.IsCell(new StructureObj(new AnnotationService.Types.Structure { ID = 2, TypeID = 247, ParentID = 1 })), "a caveola in the cell");
            Assert.IsFalse(AutoPolygonizeSelection.IsCell(null), "a structure not loaded yet");
        }

        /// <summary>"Auto Polygonize One Cell…": with a target set, only that cell's circles qualify; without one, every cell's.</summary>
        [TestMethod]
        public void TargetCellLimitsAutoPolygonizeToThatCell()
        {
            StructureObj target = new(new AnnotationService.Types.Structure { ID = 8892, TypeID = 1 });
            StructureObj other = new(new AnnotationService.Types.Structure { ID = 8890, TypeID = 1 });
            Assert.IsTrue(AutoPolygonizeSelection.IsTargetCell(other, null), "no target: every cell");
            Assert.IsTrue(AutoPolygonizeSelection.IsTargetCell(target, 8892));
            Assert.IsFalse(AutoPolygonizeSelection.IsTargetCell(other, 8892));
            Assert.IsFalse(AutoPolygonizeSelection.IsTargetCell(null, 8892), "a structure not loaded yet");
        }

        [TestMethod]
        public void TargetCellIdClearsOnNullOrNonPositive()
        {
            long? saved = AutoPolygonizeSelection.TargetCellId;
            try
            {
                AutoPolygonizeSelection.TargetCellId = 8892;
                Assert.AreEqual(8892L, AutoPolygonizeSelection.TargetCellId);
                AutoPolygonizeSelection.TargetCellId = 0;
                Assert.IsNull(AutoPolygonizeSelection.TargetCellId);
                AutoPolygonizeSelection.TargetCellId = 5;
                AutoPolygonizeSelection.TargetCellId = null;
                Assert.IsNull(AutoPolygonizeSelection.TargetCellId);
            }
            finally
            {
                AutoPolygonizeSelection.TargetCellId = saved;
            }
        }

        [TestMethod]
        public void NonCirclesAreNotEligible()
        {
            Rectangle inset = AutoPolygonizeSelection.InsetBounds(new Rectangle(0, 100, 0, 100));
            Assert.IsFalse(AutoPolygonizeSelection.IsEligibleCircle(LocationType.POLYGON, new Vector2(50, 50), inset));
            Assert.IsFalse(AutoPolygonizeSelection.IsEligibleCircle(LocationType.CURVEPOLYGON, new Vector2(50, 50), inset));
        }

        [TestMethod]
        public void IndexOfNearestPicksTheClosestItem()
        {
            Vector2 onCenter = new(50, 50);
            Vector2 near = new(60, 50);
            Vector2 far = new(90, 90);

            int index = AutoPolygonizeSelection.IndexOfNearest(
                [far, near, onCenter],
                position => position,
                new Vector2(50, 50));

            Assert.AreEqual(2, index);
        }

        [TestMethod]
        public void IndexOfNearestKeepsEqualDistanceInputOrder()
        {
            Vector2 right = new(60, 50);
            Vector2 left = new(40, 50);

            int index = AutoPolygonizeSelection.IndexOfNearest(
                [right, left],
                position => position,
                new Vector2(50, 50));

            Assert.AreEqual(0, index);
        }

        [TestMethod]
        public void IndexOfNearestIsMinusOneForAnEmptyQueue()
        {
            Assert.AreEqual(-1, AutoPolygonizeSelection.IndexOfNearest(
                new List<Vector2>(),
                position => position,
                new Vector2(50, 50)));
        }

        [TestMethod]
        public void IndexOfNearestFollowsAMovedPriorityPoint()
        {
            List<Vector2> queue = [new(10, 10), new(50, 50), new(90, 90)];

            Assert.AreEqual(1, AutoPolygonizeSelection.IndexOfNearest(queue, position => position, new Vector2(50, 50)));
            Assert.AreEqual(2, AutoPolygonizeSelection.IndexOfNearest(queue, position => position, new Vector2(85, 80)));
            Assert.AreEqual(0, AutoPolygonizeSelection.IndexOfNearest(queue, position => position, new Vector2(0, 5)));
        }

        [TestMethod]
        public void QueuePriorityPointIsTheCursorWhenItIsOverTheView()
        {
            Rectangle view = new(0, 100, 0, 100);
            Vector2 cursor = new(20, 80);

            Assert.AreEqual(cursor, AutoPolygonizeSelection.QueuePriorityPoint(cursor, view));
        }

        [TestMethod]
        public void QueuePriorityPointIsTheViewCentreWithoutACursorOverTheView()
        {
            Rectangle view = new(0, 100, 0, 100);

            Assert.AreEqual(view.Center, AutoPolygonizeSelection.QueuePriorityPoint(null, view));
            Assert.AreEqual(view.Center, AutoPolygonizeSelection.QueuePriorityPoint(new Vector2(150, 50), view));
        }

        [TestMethod]
        public void PreferAnnotationForSingleClickKeepsCircleEditableUnderProposal()
        {
            object circle = new object();
            object proposal = new object();

            Assert.AreSame(circle, AutoPolygonizeSelection.PreferAnnotationForSingleClick(circle, proposal));
            Assert.AreSame(proposal, AutoPolygonizeSelection.PreferAnnotationForSingleClick(null, proposal));
            Assert.IsNull(AutoPolygonizeSelection.PreferAnnotationForSingleClick(null, null));
        }

        [TestMethod]
        public void DistanceToAnyRingIsHollowNotFilled()
        {
            // Closed square: center is far from the ring so interior clicks miss the proposal band.
            Polygon square = new(
            [
                new Vector2(0, 0), new Vector2(10, 0), new Vector2(10, 10), new Vector2(0, 10), new Vector2(0, 0)
            ]);
            double centerDistance = AutoPolygonizeSelection.DistanceToAnyRing(square, new Vector2(5, 5));
            double edgeDistance = AutoPolygonizeSelection.DistanceToAnyRing(square, new Vector2(10, 5));

            Assert.IsTrue(centerDistance > 4.9, $"Expected interior distance near 5, got {centerDistance}");
            Assert.IsTrue(edgeDistance < 0.01, $"Expected on-edge distance near 0, got {edgeDistance}");
        }

        [TestMethod]
        public void ZeroNanometerMinRadiusAcceptsAnyPositiveRadius()
        {
            Assert.IsTrue(AutoPolygonizeSelection.MeetsMinRadiusNanometers(0.01, 1, 0));
            Assert.IsFalse(AutoPolygonizeSelection.MeetsMinRadiusNanometers(0, 1, 0));
        }

        [TestMethod]
        public void SeventyFiveNanometerMinRadiusRejectsSmallerCircles()
        {
            const double nmPerWorld = 1;
            const double minRadiusNm = 75;

            Assert.IsTrue(AutoPolygonizeSelection.MeetsMinRadiusNanometers(75, nmPerWorld, minRadiusNm));
            Assert.IsFalse(AutoPolygonizeSelection.MeetsMinRadiusNanometers(74.9, nmPerWorld, minRadiusNm));
            Rectangle view = new(-1000, 1000, -1000, 1000);
            Rectangle inset = AutoPolygonizeSelection.InsetBounds(view);
            Assert.IsTrue(AutoPolygonizeSelection.IsEligibleCircle(
                LocationType.CIRCLE,
                new Vector2(50, 50),
                inset,
                view,
                75,
                nmPerWorld,
                minRadiusNm));
            Assert.IsFalse(AutoPolygonizeSelection.IsEligibleCircle(
                LocationType.CIRCLE,
                new Vector2(50, 50),
                inset,
                view,
                74.9,
                nmPerWorld,
                minRadiusNm));
        }

        [TestMethod]
        public void CircleThatExtendsOffViewIsNotEligible()
        {
            Rectangle view = new(0, 100, 0, 100);
            Rectangle inset = AutoPolygonizeSelection.InsetBounds(view);
            Assert.IsFalse(AutoPolygonizeSelection.IsEligibleCircle(
                LocationType.CIRCLE,
                new Vector2(50, 50),
                inset,
                view,
                51,
                1,
                0));
        }

        [TestMethod]
        public void FullyVisibleCircleInsideFivePercentInsetIsEligible()
        {
            Rectangle view = new(0, 100, 0, 100);
            Rectangle inset = AutoPolygonizeSelection.InsetBounds(view);
            Assert.IsTrue(AutoPolygonizeSelection.IsEligibleCircle(
                LocationType.CIRCLE,
                new Vector2(50, 50),
                inset,
                view,
                10,
                1,
                0));
        }

        [TestMethod]
        public void LargeCircleThatFitsOnScreenIsEligible()
        {
            Rectangle view = new(0, 1000, 0, 1000);
            Rectangle inset = AutoPolygonizeSelection.InsetBounds(view);
            const double radius = 400;

            Assert.IsTrue(AutoPolygonizeSelection.IsCircleEntirelyInside(new Vector2(500, 500), radius, view));
            Assert.IsTrue(AutoPolygonizeSelection.IsEligibleCircle(
                LocationType.CIRCLE,
                new Vector2(500, 500),
                inset,
                view,
                radius,
                1,
                0));
        }

        [TestMethod]
        public void ShouldUploadEncodedCaptureWhenBoundsUnchanged()
        {
            Rectangle bounds = new(0, 100, 0, 100);
            Assert.IsTrue(SegmentationViewportSession.AreViewportBoundsSimilar(bounds, bounds));
        }

        [TestMethod]
        public void ShouldNotUploadEncodedCaptureWhenViewMovedAfterEncode()
        {
            Rectangle captured = new(0, 100, 0, 100);
            Rectangle current = new(50, 150, 0, 100);
            Assert.IsFalse(SegmentationViewportSession.AreViewportBoundsSimilar(captured, current));
        }

        [TestMethod]
        public void ShouldUploadEncodedCaptureWhenViewNudgeIsWithinTolerance()
        {
            Rectangle captured = new(0, 100, 0, 100);
            Rectangle current = new(0.5, 100.5, 0.5, 100.5);
            Assert.IsTrue(SegmentationViewportSession.AreViewportBoundsSimilar(captured, current));
        }

        [TestMethod]
        public void ShouldNotPublishWhenViewMovedAfterCapture()
        {
            Rectangle captured = new(0, 100, 0, 100);
            Rectangle live = new(40, 140, 0, 100);
            Assert.IsFalse(SegmentationViewportSession.AreViewportBoundsSimilar(captured, live));
        }

        [TestMethod]
        public void CacheSkipsUnchangedCircleAndRerunsAfterUpdate()
        {
            AutoPolygonizeCache cache = new();
            DateTime first = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            DateTime second = first.AddMinutes(1);

            Assert.IsTrue(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE));
            cache.RememberProposal(7, 1, first, LocationType.CIRCLE);
            Assert.IsFalse(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE));
            Assert.IsTrue(cache.ShouldProcess(7, 1, second, LocationType.CIRCLE));
        }

        [TestMethod]
        public void InvalidateProposalRerunsCircleAndLeavesDismissedCircleSkipped()
        {
            AutoPolygonizeCache cache = new();
            DateTime first = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

            cache.RememberProposal(7, 1, first, LocationType.CIRCLE);
            cache.InvalidateProposal(7);
            Assert.IsTrue(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE));

            cache.Dismiss(9, 1, first);
            cache.InvalidateProposal(9);
            Assert.IsFalse(cache.ShouldProcess(9, 1, first, LocationType.CIRCLE));
        }

        [TestMethod]
        public void ConvertedPolygonIsNotProcessedAndRemoveClearsProposal()
        {
            AutoPolygonizeCache cache = new();
            DateTime first = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

            cache.RememberProposal(7, 1, first, LocationType.CIRCLE);
            Assert.IsFalse(cache.ShouldProcess(7, 1, first, LocationType.CURVEPOLYGON));
            cache.Remove(7);
            Assert.IsFalse(cache.ShouldProcess(7, 1, first, LocationType.CURVEPOLYGON));
            Assert.IsTrue(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE));
        }

        [TestMethod]
        public void DismissInvalidatesRequestStartedBeforeIt()
        {
            AutoPolygonizeCache cache = new();
            DateTime first = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

            int generation = cache.MarkPending(9, 1, null, null);
            Assert.IsTrue(cache.IsGenerationCurrent(9, generation));

            cache.Dismiss(9, 1, first);

            Assert.IsFalse(
                cache.IsGenerationCurrent(9, generation),
                "A response to a request that started before the reject must be dropped, not republished.");
            Assert.IsFalse(cache.ShouldProcess(9, 1, first, LocationType.CIRCLE));
        }

        [TestMethod]
        public void DismissedCircleIsSkippedUntilUpdated()
        {
            AutoPolygonizeCache cache = new();
            DateTime first = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            DateTime second = first.AddMinutes(1);

            cache.Dismiss(9, 1, first);
            Assert.IsFalse(cache.ShouldProcess(9, 1, first, LocationType.CIRCLE));
            Assert.IsTrue(cache.ShouldProcess(9, 1, second, LocationType.CIRCLE));
        }

        [TestMethod]
        public void OtherStructureFilterKeepsDifferentParentsAndTypes()
        {
            long[] excludeSelf = [22974];
            Assert.IsFalse(CircleSegmentationPrompts.IsOtherStructure(22974, 100, excludeSelf, 100));
            Assert.IsFalse(CircleSegmentationPrompts.IsOtherStructure(1, 100, excludeSelf, 100));
            Assert.IsTrue(CircleSegmentationPrompts.IsOtherStructure(169829, 200, excludeSelf, 100));
            Assert.IsTrue(CircleSegmentationPrompts.IsOtherStructure(32227, null, excludeSelf, 100));
        }

        /// <summary>Structure parent chain used by the child-structure tests: 100 -> 110 -> 111, 200 is a root.</summary>
        private static readonly Dictionary<long, long?> StructureParents = new()
        {
            [100] = null,
            [110] = 100,
            [111] = 110,
            [200] = null,
            [300] = 301,
            [301] = 300,
        };

        private static long? ParentOf(long structureId) =>
            StructureParents.TryGetValue(structureId, out long? parent) ? parent : null;

        [TestMethod]
        public void DescribePromptsReportsLocationStructureAndCounts()
        {
            Vector2[] foreground = [new Vector2(1234.4, 5678.6), new Vector2(1, 2)];
            Vector2[] userBackground = [new Vector2(9, 9)];
            SegmentationBackgroundShapes shapes = new();
            shapes.AddCircle(new Circle(new Vector2(50, 50), 5));
            shapes.AddCircle(new Circle(new Vector2(80, 80), 5));

            string line = CircleSegmentationPrompts.DescribePrompts(
                "auto-circle", [15320L], 100, [], foreground, userBackground, shapes, ParentOf);

            Assert.AreEqual(
                "Prompts source=auto-circle loc=[15320] structure=100 fg=2 fg0=(1234,5679) bgClicks=1 bgShapes=2 visible=0 " +
                "otherAnnotations=0 shapesFrom=[] sameStructure=[] childStructure=[]",
                line);
        }

        [TestMethod]
        public void DescribePromptsHandlesMissingLocationStructureAndForeground()
        {
            string line = CircleSegmentationPrompts.DescribePrompts(
                "context-menu", null, null, [], [], null, null);

            Assert.AreEqual(
                "Prompts source=context-menu loc=[-] structure=- fg=0 fg0=none bgClicks=0 bgShapes=0 visible=0 " +
                "otherAnnotations=0 shapesFrom=[] sameStructure=[] childStructure=[]",
                line);
        }

        [TestMethod]
        public void LocationsOfChildStructuresAreNotBackground()
        {
            long[] excludeSelf = [1];

            // Direct child (110) and grandchild (111) of the segmented structure (100).
            Assert.IsFalse(CircleSegmentationPrompts.IsOtherStructure(50, 110, excludeSelf, 100, ParentOf));
            Assert.IsFalse(CircleSegmentationPrompts.IsOtherStructure(51, 111, excludeSelf, 100, ParentOf));
        }

        [TestMethod]
        public void LocationsOfUnrelatedAndAncestorStructuresStayBackground()
        {
            long[] excludeSelf = [1];

            // Unrelated root structure.
            Assert.IsTrue(CircleSegmentationPrompts.IsOtherStructure(50, 200, excludeSelf, 100, ParentOf));
            // Segmenting the child (110): its parent (100) is an ancestor, not a descendant, so it stays background.
            Assert.IsTrue(CircleSegmentationPrompts.IsOtherStructure(50, 100, excludeSelf, 110, ParentOf));
            // A structure under a different root is unrelated to the segmented structure (200).
            Assert.IsTrue(CircleSegmentationPrompts.IsOtherStructure(50, 111, excludeSelf, 200, ParentOf));
        }

        [TestMethod]
        public void ChildStructuresAreIgnoredWithoutALookupOrATargetStructure()
        {
            long[] excludeSelf = [1];

            Assert.IsTrue(CircleSegmentationPrompts.IsOtherStructure(50, 110, excludeSelf, 100));
            Assert.IsTrue(CircleSegmentationPrompts.IsOtherStructure(50, 110, excludeSelf, null, ParentOf));
        }

        [TestMethod]
        public void StructureWithUnresolvedParentIsNotADescendant()
        {
            Assert.IsFalse(CircleSegmentationPrompts.IsDescendantStructure(999, 100, ParentOf));
            Assert.IsFalse(CircleSegmentationPrompts.IsDescendantStructure(100, 100, ParentOf));
        }

        [TestMethod]
        public void ParentCycleTerminatesAndIsNotADescendantOfAnOutsider()
        {
            Assert.IsFalse(CircleSegmentationPrompts.IsDescendantStructure(300, 100, ParentOf));
            Assert.IsTrue(CircleSegmentationPrompts.IsDescendantStructure(300, 301, ParentOf));
        }

        [TestMethod]
        public void ProposalLineWidthIsHalfResizeBandClampedToTwoAndSixTimesOriginal()
        {
            Assert.AreEqual(4.0, AutoPolygonizeSelection.ProposalLineWidth(16, 1), 1e-6);
            Assert.AreEqual(5.0, AutoPolygonizeSelection.ProposalLineWidth(80, 1), 1e-6);
            Assert.AreEqual(10.0, AutoPolygonizeSelection.ProposalLineWidth(160, 1), 1e-6);
            Assert.AreEqual(12.0, AutoPolygonizeSelection.ProposalLineWidth(256, 1), 1e-6);
            Assert.AreEqual(40.0, AutoPolygonizeSelection.ProposalLineWidth(80, 10), 1e-6);
            Assert.AreEqual(120.0, AutoPolygonizeSelection.ProposalLineWidth(2000, 10), 1e-6);
        }

        [TestMethod]
        public void ProposalKeepsACopyOfLastSentPrompts()
        {
            Polygon square = Square(0, 0, 10);
            List<Vector2> foreground = [new Vector2(1, 1)];
            AutoPolygonizeProposal proposal = new(
                null!,
                7,
                1,
                DateTime.UtcNow,
                8,
                square,
                [],
                foregroundPrompts: foreground);

            Assert.AreEqual(1, proposal.ForegroundPrompts.Count);
            Assert.AreEqual(new Vector2(1, 1), proposal.ForegroundPrompts[0]);

            foreground.Add(new Vector2(9, 9));
            Assert.AreEqual(1, proposal.ForegroundPrompts.Count);
        }

        [TestMethod]
        public void SimplifyProposalRemovesRedundantVertices()
        {
            Polygon polygon = new(
            [
                new Vector2(0, 0),
                new Vector2(2, 0.1),
                new Vector2(4, -0.1),
                new Vector2(6, 0.1),
                new Vector2(8, -0.1),
                new Vector2(10, 0),
                new Vector2(10.1, 2),
                new Vector2(9.9, 4),
                new Vector2(10.1, 6),
                new Vector2(9.9, 8),
                new Vector2(10, 10),
                new Vector2(8, 10.1),
                new Vector2(6, 9.9),
                new Vector2(4, 10.1),
                new Vector2(2, 9.9),
                new Vector2(0, 10),
                new Vector2(-0.1, 8),
                new Vector2(0.1, 6),
                new Vector2(-0.1, 4),
                new Vector2(0.1, 2),
                new Vector2(0, 0)
            ]);

            Polygon simplified = AutoPolygonizeSelection.SimplifyProposal(polygon, 1.0);

            Assert.IsTrue(simplified.ExteriorRing.Length < polygon.ExteriorRing.Length);
            Assert.IsTrue(simplified.TotalUniqueVertices <= 8);
            Assert.IsFalse(simplified.ExteriorSegments.SelfIntersects(LineSetOrdering.Closed));
        }

        /// <summary>
        /// The created-shape threshold keeps a 10-pixel lobe and every corner. A looser threshold drops the lobe's
        /// shoulders and the corner (0,20) but still keeps the tip, an extreme of the outline, and stays within its
        /// tolerance of every source vertex. Before the closed-ring Douglas-Peucker fix the looser outline lost the tip
        /// instead, because the reduction never judged the last distinct vertex.
        /// </summary>
        [TestMethod]
        public void CreatedShapeSimplifyKeepsALobeAndALooserThresholdKeepsItsTip()
        {
            Polygon polygon = new(
            [
                new Vector2(0, 0),
                new Vector2(40, 0),
                new Vector2(40, 20),
                new Vector2(24, 20),
                new Vector2(20, 30),
                new Vector2(16, 20),
                new Vector2(0, 20),
                new Vector2(0, 0)
            ]);
            Vector2 lobeTip = new(20, 30);

            const double looserTolerance = 24;
            Polygon createdControl = AutoPolygonizeSelection.SimplifyProposal(polygon, AutoPolygonizeSelection.CreatedShapeSimplifyPixels);
            Polygon looserControl = AutoPolygonizeSelection.SimplifyProposal(polygon, looserTolerance);
            Polygon created = new(createdControl.ExteriorRing.CalculateCurvePoints(8, true));
            Polygon looser = new(looserControl.ExteriorRing.CalculateCurvePoints(8, true));

            Assert.IsTrue(polygon.ExteriorRing.All(p => created.Distance(p) <= AutoPolygonizeSelection.CreatedShapeSimplifyPixels + 0.5));
            Assert.IsTrue(looserControl.TotalUniqueVertices < createdControl.TotalUniqueVertices);
            Assert.IsTrue(looserControl.ExteriorRing.Contains(lobeTip));
            Assert.IsTrue(polygon.ExteriorRing.All(p => looser.Distance(p) <= looserTolerance + 0.5));
        }

        [TestMethod]
        public void SimplifyProposalFitsCurveControlPointsWithinTolerance()
        {
            List<Vector2> ring = [];
            const int samples = 80;
            for (int i = 0; i < samples; i++)
            {
                double t = 2 * Math.PI * i / samples;
                ring.Add(new Vector2(50 * Math.Cos(t), 30 * Math.Sin(t)));
            }

            ring.Add(ring[0]);
            Polygon original = new(ring);

            const double tolerance = 1.0;
            Polygon fitted = AutoPolygonizeSelection.SimplifyProposal(original, tolerance);

            Assert.IsTrue(fitted.TotalUniqueVertices < original.TotalUniqueVertices,
                $"Fit should reduce vertices {original.TotalUniqueVertices} -> {fitted.TotalUniqueVertices}");
            Assert.IsFalse(fitted.ExteriorSegments.SelfIntersects(LineSetOrdering.Closed));

            Polygon fittedCurve = new(fitted.ExteriorRing.CalculateCurvePoints(8, true));
            double maxDistance = 0;
            foreach (Vector2 p in original.ExteriorRing)
            {
                double distance = fittedCurve.Distance(p);
                if (distance > maxDistance)
                    maxDistance = distance;
            }

            // Half-budget DP + half-budget Catmull: stay within one full travel of the mask.
            Assert.IsTrue(maxDistance <= tolerance + 0.5,
                $"Fitted curve drifted {maxDistance} from original (limit {tolerance + 0.5})");
        }

        [TestMethod]
        public void PersistSimplifyCollapsesADensePostBooleanRing()
        {
            // STDifference-style densification: many colinear samples along a rectangle.
            List<Vector2> ring = [];
            for (int x = 0; x <= 40; x++)
                ring.Add(new Vector2(x, 0));
            for (int y = 1; y <= 20; y++)
                ring.Add(new Vector2(40, y));
            for (int x = 39; x >= 0; x--)
                ring.Add(new Vector2(x, 20));
            for (int y = 19; y >= 0; y--)
                ring.Add(new Vector2(0, y));

            Polygon dense = new(ring);
            Polygon simplified = AutoPolygonizeSelection.SimplifyForCreatedShape(dense, downsample: 1.0);

            Assert.IsTrue(dense.TotalUniqueVertices > 80);
            Assert.IsTrue(simplified.TotalUniqueVertices < dense.TotalUniqueVertices / 4,
                $"Persist fit should collapse densified rings {dense.TotalUniqueVertices} -> {simplified.TotalUniqueVertices}");
            Assert.IsFalse(simplified.ExteriorSegments.SelfIntersects(LineSetOrdering.Closed));
        }

        [TestMethod]
        public void CreatedShapeSimplifyWorldFloorsAtPenThresholdWhenZoomedIn()
        {
            int floor = WebAnnotation.Properties.Settings.Default.PenSimplifyThreshold;
            if (floor < 1)
                floor = 1;
            Assert.AreEqual(floor, AutoPolygonizeSelection.CreatedShapeSimplifyWorld(0.1));
            Assert.AreEqual(
                AutoPolygonizeSelection.CreatedShapeSimplifyPixels * 16,
                AutoPolygonizeSelection.CreatedShapeSimplifyWorld(16));
        }

        [TestMethod]
        public void FitMinErrorCurvePolygonTracksDenseEllipseWithinTolerance()
        {
            List<Vector2> ring = [];
            const int samples = 120;
            for (int i = 0; i < samples; i++)
            {
                double t = 2 * Math.PI * i / samples;
                // ~4-unit spacing on a gentle ellipse (edge-snap / logit sample density).
                ring.Add(new Vector2(80 * Math.Cos(t), 50 * Math.Sin(t)));
            }

            ring.Add(ring[0]);
            Polygon original = new(ring);
            const double tolerance = 3.0;

            Polygon fitted = AutoPolygonizeSelection.FitMinErrorCurvePolygon(original, tolerance);
            Polygon viaProposal = AutoPolygonizeSelection.SimplifyProposal(original, tolerance);

            Assert.IsTrue(fitted.TotalUniqueVertices < original.TotalUniqueVertices,
                $"Min-error fit should reduce vertices {original.TotalUniqueVertices} -> {fitted.TotalUniqueVertices}");
            Assert.IsFalse(fitted.ExteriorSegments.SelfIntersects(LineSetOrdering.Closed));

            Polygon fittedCurve = new(fitted.ExteriorRing.CalculateCurvePoints(8, true));
            double maxDistance = 0;
            foreach (Vector2 p in original.ExteriorRing)
            {
                double distance = fittedCurve.Distance(p);
                if (distance > maxDistance)
                    maxDistance = distance;
            }

            Assert.IsTrue(maxDistance <= tolerance + 0.5,
                $"Min-error curve drifted {maxDistance} from original (limit {tolerance + 0.5})");

            // Distinct from SimplifyProposal: both must remain callable for comparison.
            Assert.IsNotNull(viaProposal);
            Assert.IsTrue(viaProposal.TotalUniqueVertices < original.TotalUniqueVertices);
        }

        [TestMethod]
        public void SimplifyRingsCollapsesColinearEdgeSamples()
        {
            List<Vector2> ring = [];
            for (int x = 0; x < 40; x++)
                ring.Add(new Vector2(x, 0));
            for (int y = 0; y < 40; y++)
                ring.Add(new Vector2(40, y));
            for (int x = 40; x > 0; x--)
                ring.Add(new Vector2(x, 40));
            for (int y = 40; y > 0; y--)
                ring.Add(new Vector2(0, y));
            ring.Add(ring[0]);

            Polygon dense = new(ring);
            Polygon simplified = SegmentationMaskPolygonizer.SimplifyRings(dense, 2.0);

            Assert.IsTrue(simplified.TotalUniqueVertices <= 4);
            Assert.IsTrue(simplified.TotalUniqueVertices < dense.TotalUniqueVertices / 4);
            Assert.IsFalse(simplified.ExteriorSegments.SelfIntersects(LineSetOrdering.Closed));
        }

        [TestMethod]
        public void SimplePolygonProducesOneNegativePointPerTriangle()
        {
            Polygon square = new(
            [
                new Vector2(0, 0),
                new Vector2(10, 0),
                new Vector2(10, 10),
                new Vector2(0, 10),
                new Vector2(0, 0)
            ]);

            var points = AnnotationPointExtensions.GetPolygonTriangleCentroidPoints(square);
            var mesh = square.Triangulate();

            Assert.AreEqual(mesh.Faces.Count, points.Count);
            Assert.IsTrue(points.Count >= 2);
            foreach (Vector2 point in points)
                Assert.IsTrue(square.Contains(point));
        }

        [TestMethod]
        public void ConcavePolygonNegativePointsStayInside()
        {
            Polygon concave = new(
            [
                new Vector2(0, 0),
                new Vector2(10, 0),
                new Vector2(10, 3),
                new Vector2(3, 3),
                new Vector2(3, 10),
                new Vector2(0, 10),
                new Vector2(0, 0)
            ]);

            var points = AnnotationPointExtensions.GetPolygonTriangleCentroidPoints(concave);

            Assert.IsTrue(points.Count >= 2);
            foreach (Vector2 point in points)
                Assert.IsTrue(concave.Contains(point));
        }

        [TestMethod]
        public void DecimateCentroidsKeepsDistantSmallPointsAndEqualAreas()
        {
            double largestArea = 2 * Math.PI;
            PolygonTriangleCentroid[] samples =
            [
                new(new Vector2(0, 0), largestArea),
                new(new Vector2(0.5, 0), 1),
                new(new Vector2(10, 0), 1),
                new(new Vector2(0.1, 0), largestArea)
            ];

            IReadOnlyList<Vector2> kept = PolygonSegmentationPrompts.DecimateCentroids(samples);

            Assert.AreEqual(3, kept.Count);
            Assert.AreEqual(new Vector2(0, 0), kept[0]);
            Assert.AreEqual(new Vector2(0.1, 0), kept[1]);
            Assert.AreEqual(new Vector2(10, 0), kept[2]);
        }

        [TestMethod]
        public void PolygonSegmentationPointsUseUnsmoothedControlRingNotSmoothedVolumeShape()
        {
            Polygon unsmoothed = CreateRegularPolygon(6, 20);
            Polygon smoothed = unsmoothed.Smooth(Geometry.Global.NumClosedCurveInterpolationPoints);

            IReadOnlyList<Vector2> prompts = PolygonSegmentationPrompts.CreateMosaicForegroundPoints(unsmoothed);
            IReadOnlyList<Vector2> fromControlRing = AnnotationPointExtensions.GetPolygonTriangleCentroidPoints(unsmoothed);
            IReadOnlyList<Vector2> ifSmoothed = AnnotationPointExtensions.GetPolygonTriangleCentroidPoints(smoothed);
            IReadOnlyList<Vector2> largest = [.. AnnotationPointExtensions.GetPolygonTriangleCentroidSamples(unsmoothed)
                .OrderByDescending(sample => sample.Area)
                .Take(1)
                .Select(sample => sample.Point)];

            Assert.IsTrue(prompts.Count > 0);
            Assert.IsTrue(prompts.Count <= fromControlRing.Count);
            foreach (Vector2 prompt in prompts)
            {
                Assert.IsTrue(fromControlRing.Any(raw =>
                    Math.Abs(raw.X - prompt.X) < 1e-6 && Math.Abs(raw.Y - prompt.Y) < 1e-6));
            }

            Assert.AreEqual(1, largest.Count);
            Assert.IsTrue(prompts.Any(prompt =>
                Math.Abs(prompt.X - largest[0].X) < 1e-6 && Math.Abs(prompt.Y - largest[0].Y) < 1e-6));
            Assert.IsTrue(ifSmoothed.Count > prompts.Count);
        }

        [TestMethod]
        public void HolePolygonNegativePointsAvoidInteriorHole()
        {
            Polygon outer = new(
            [
                new Vector2(0, 0),
                new Vector2(10, 0),
                new Vector2(10, 10),
                new Vector2(0, 10),
                new Vector2(0, 0)
            ]);
            Polygon hole = new(
            [
                new Vector2(3, 3),
                new Vector2(7, 3),
                new Vector2(7, 7),
                new Vector2(3, 7),
                new Vector2(3, 3)
            ]);
            outer.AddInteriorRing(hole);

            var points = AnnotationPointExtensions.GetPolygonTriangleCentroidPoints(outer);

            Assert.IsTrue(points.Count >= 1);
            foreach (Vector2 point in points)
            {
                Assert.IsTrue(outer.Contains(point));
                Assert.IsFalse(hole.Contains(point));
            }
        }

        [TestMethod]
        public void CacheRemoveAllowsSameLastModifiedAgain()
        {
            AutoPolygonizeCache cache = new();
            DateTime first = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

            cache.RememberProposal(7, 1, first, LocationType.CIRCLE);
            Assert.IsFalse(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE));
            cache.Remove(7);
            Assert.IsTrue(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE));
        }

        [TestMethod]
        public void GeometryPropertyNamesAreRecognized()
        {
            Assert.IsTrue(AutoPolygonizeSelection.IsGeometryProperty(nameof(LocationObj.MosaicShape)));
            Assert.IsTrue(AutoPolygonizeSelection.IsGeometryProperty(nameof(LocationObj.Width)));
            Assert.IsFalse(AutoPolygonizeSelection.IsGeometryProperty(nameof(LocationObj.VolumeShape)));
            Assert.IsFalse(AutoPolygonizeSelection.IsGeometryProperty(nameof(LocationObj.Position)));
            Assert.IsFalse(AutoPolygonizeSelection.IsGeometryProperty(nameof(LocationObj.Radius)));
            Assert.IsFalse(AutoPolygonizeSelection.IsGeometryProperty(null));
            Assert.IsFalse(AutoPolygonizeSelection.IsGeometryProperty(""));
            Assert.IsFalse(AutoPolygonizeSelection.IsGeometryProperty(nameof(LocationObj.TypeCode)));
        }

        [TestMethod]
        public void GeometryCommitDropsSkipAndKeepsUploadContext()
        {
            AutoPolygonizeCache cache = new();
            DateTime first = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            AutoPolygonizeUploadContext upload = new(4, new Rectangle(0, 100, 0, 100), 64, 64);
            int invalidated = 0;
            cache.GeometryInvalidated += (_, _, _) => invalidated++;

            cache.RememberProposal(7, 1, first, LocationType.CIRCLE, upload: upload);
            cache.ProcessPropertyChanged(7, nameof(LocationObj.MosaicShape), LocationType.CIRCLE);

            Assert.AreEqual(1, invalidated);
            Assert.IsTrue(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE));
            Assert.IsTrue(cache.TryGetUploadContext(7, out AutoPolygonizeUploadContext kept));
            Assert.AreEqual(4, kept.Downsample, 1e-6);
        }

        [TestMethod]
        public void ClearSectionDoesNotTouchOtherSections()
        {
            AutoPolygonizeCache cache = new();
            DateTime first = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            cache.RememberProposal(7, 1, first, LocationType.CIRCLE);
            cache.RememberProposal(8, 2, first, LocationType.CIRCLE);

            cache.ClearSection(1);

            Assert.IsTrue(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE));
            Assert.IsFalse(cache.ShouldProcess(8, 2, first, LocationType.CIRCLE));
        }

        [TestMethod]
        public void RememberSubscribesAndRemoveUnsubscribes()
        {
            AutoPolygonizeCache cache = new();
            DateTime first = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            LocationObj location = new();
            location.TypeCode = LocationType.CIRCLE;

            cache.RememberProposal(location.ID, location.Section, first, LocationType.CIRCLE, location);
            int generation = cache.MarkPending(location.ID, location.Section, location, null);
            Assert.IsTrue(cache.IsGenerationCurrent(location.ID, generation));

            cache.Remove(location.ID);
            Assert.IsFalse(cache.IsGenerationCurrent(location.ID, generation));
        }

        [TestMethod]
        public void TypeCodeLeavingCircleForgetsLocation()
        {
            AutoPolygonizeCache cache = new();
            DateTime first = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            LocationObj location = new();
            location.TypeCode = LocationType.CIRCLE;
            int forgotten = 0;
            cache.LocationForgotten += _ => forgotten++;

            cache.RememberProposal(location.ID, location.Section, first, LocationType.CIRCLE, location);
            int generation = cache.MarkPending(location.ID, location.Section, location, null);
            location.TypeCode = LocationType.POLYGON;

            Assert.AreEqual(1, forgotten);
            Assert.IsFalse(cache.IsGenerationCurrent(location.ID, generation));
        }

        [TestMethod]
        public void MatchingProposalResubmitsOnlyWhenResolvedTileDownsampleChanges()
        {
            AutoPolygonizeCache cache = new();
            DateTime first = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

            cache.RememberProposal(7, 1, first, LocationType.CIRCLE, completedDownsample: 2);
            Assert.IsFalse(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE, liveDownsample: 2));
            Assert.IsFalse(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE, liveDownsample: 1.5));
            Assert.IsFalse(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE, liveDownsample: 4));
            Assert.IsFalse(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE, liveDownsample: 1));

            cache.RememberProposal(7, 1, first, LocationType.CIRCLE, completedDownsample: 1);
            Assert.IsFalse(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE, liveDownsample: 1));
            Assert.IsFalse(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE, liveDownsample: 0.8));
            Assert.IsFalse(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE, liveDownsample: 1.21));
        }

        [TestMethod]
        public void InvalidateCompletionsAtOtherTileDownsampleClearsSkipOnZoomOutPastDs1()
        {
            AutoPolygonizeCache cache = new();
            DateTime first = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

            cache.RememberProposal(7, 1, first, LocationType.CIRCLE, completedDownsample: 1);
            Assert.IsFalse(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE, liveDownsample: 1));

            cache.InvalidateCompletionsAtOtherTileDownsample(2);
            Assert.IsTrue(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE, liveDownsample: 1.21));
        }

        [TestMethod]
        public void InvalidateCompletionsAtOtherTileDownsampleKeepsSkipWhenStoredLevelIsAlready1()
        {
            AutoPolygonizeCache cache = new();
            DateTime first = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

            cache.RememberProposal(7, 1, first, LocationType.CIRCLE, completedDownsample: 1.21);
            Assert.IsFalse(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE, liveDownsample: 2));

            cache.InvalidateCompletionsAtOtherTileDownsample(1);
            Assert.IsFalse(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE, liveDownsample: 1));

            cache.InvalidateCompletionsAtOtherTileDownsample(2);
            Assert.IsTrue(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE, liveDownsample: 1));
        }

        [TestMethod]
        public void DismissedCircleStaysSkippedWhenViewGetsFiner()
        {
            AutoPolygonizeCache cache = new();
            DateTime first = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

            cache.Dismiss(9, 1, first);
            Assert.IsFalse(cache.ShouldProcess(9, 1, first, LocationType.CIRCLE, liveDownsample: 1));
        }

        [TestMethod]
        public void UploadDownsampleBaselineStaysSkippedWhenResolvedLevelIs1()
        {
            AutoPolygonizeCache cache = new();
            DateTime first = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            AutoPolygonizeUploadContext upload = new(2, new Rectangle(0, 100, 0, 100), 16, 16);

            cache.RememberProposal(7, 1, first, LocationType.CIRCLE, upload: upload);
            Assert.IsFalse(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE, liveDownsample: 2));
            Assert.IsFalse(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE, liveDownsample: 4));
            Assert.IsFalse(cache.ShouldProcess(7, 1, first, LocationType.CIRCLE, liveDownsample: 1));
        }

        [TestMethod]
        public void ResolveTileDownsampleRoundsUpAndCapsAtMax()
        {
            Assert.AreEqual(1, SegmentationViewportSession.ResolveTileDownsample(0.5));
            Assert.AreEqual(1, SegmentationViewportSession.ResolveTileDownsample(1.0));
            Assert.AreEqual(1, SegmentationViewportSession.ResolveTileDownsample(1.21));
            Assert.AreEqual(1, SegmentationViewportSession.ResolveTileDownsample(2.0));
            Assert.AreEqual(1, SegmentationViewportSession.ResolveTileDownsample(4.0));
        }

        [TestMethod]
        public void SameResolvedTileDownsample_MatchesWhenCeilLevelsAgree()
        {
            Assert.IsTrue(SegmentationViewportSession.SameResolvedTileDownsample(1.0, 1.21));
            Assert.IsTrue(SegmentationViewportSession.SameResolvedTileDownsample(1.21, 2.0));
        }

        [TestMethod]
        public void LiveCameraViewMatches_RequiresTileLevelAndBounds()
        {
            Rectangle bounds = new(0, 1000, 0, 800);
            Assert.IsTrue(SegmentationViewportSession.LiveCameraViewMatches(bounds, 2, bounds, 2));
            Assert.IsTrue(SegmentationViewportSession.LiveCameraViewMatches(bounds, 2, new Rectangle(4, 1004, 0, 800), 1.5));
            Assert.IsFalse(SegmentationViewportSession.LiveCameraViewMatches(bounds, 2, new Rectangle(20, 1020, 0, 800), 2));
            Assert.IsTrue(SegmentationViewportSession.LiveCameraViewMatches(bounds, 1.0, bounds, 1.21));
        }

        [TestMethod]
        public void StoredUploadViewMatches_ComparesStoredTileLevelWithoutReResolve()
        {
            Rectangle bounds = new(0, 1000, 0, 800);
            Assert.IsTrue(SegmentationViewportSession.StoredTileLevelMatchesLiveCamera(1, 1.21));
            Assert.IsFalse(SegmentationViewportSession.StoredTileLevelMatchesLiveCamera(2, 1.21));
            Assert.IsTrue(SegmentationViewportSession.StoredUploadViewMatches(bounds, 1, bounds, 1.0));
            Assert.IsFalse(SegmentationViewportSession.StoredUploadViewMatches(
                bounds,
                2,
                new Rectangle(20, 1020, 0, 800),
                2));
        }

        [TestMethod]
        public void OverlappingSameCellPolygonsFormOneComponentAndExcludeDisjointSibling()
        {
            Polygon left = Square(0, 0, 10);
            Polygon overlap = Square(5, 0, 10);
            Polygon far = Square(100, 0, 10);
            OverlapCandidate seed = new([1], 9, 1, left);
            List<OverlapCandidate> pool =
            [
                seed,
                new([2], 9, 1, overlap),
                new([3], 9, 1, far)
            ];

            List<OverlapCandidate> component = AutoPolygonizeSelection.CollectOverlappingSameCellComponent(seed, pool);
            long[] ids = [.. component.SelectMany(item => item.LocationIds).Distinct().OrderBy(id => id)];

            CollectionAssert.AreEqual(new long[] { 1, 2 }, ids);
        }

        [TestMethod]
        public void TwoGroupsWhoseMergedOutlinesOverlapAreGroupedAgainEvenThoughNoMembersOverlap()
        {
            // Group {1,2} grew to cover 0..60 and group {3,4} to 50..110, but 1 and 2 never touched 3 or 4 themselves.
            OverlapCandidate first = new([1, 2], 9, 1, Square(0, 0, 60));
            OverlapCandidate second = new([3, 4], 9, 1, Square(50, 0, 60));
            OverlapCandidate unrelated = new([5], 9, 1, Square(500, 0, 10));

            List<OverlapCandidate> component = AutoPolygonizeSelection.CollectOverlappingSameCellComponent(
                first,
                [first, second, unrelated]);

            long[] ids = [.. component.SelectMany(item => item.LocationIds).Distinct().OrderBy(id => id)];
            CollectionAssert.AreEqual(new long[] { 1, 2, 3, 4 }, ids);
        }

        [TestMethod]
        public void AGroupOfGroupsThatLaterOverlapsAThirdGroupIsGroupedAgain()
        {
            OverlapCandidate ab = new([1, 2], 9, 1, Square(0, 0, 60));
            OverlapCandidate cd = new([3, 4], 9, 1, Square(50, 0, 60));
            OverlapCandidate ef = new([5, 6], 9, 1, Square(100, 0, 60));

            List<OverlapCandidate> component = AutoPolygonizeSelection.CollectOverlappingSameCellComponent(ab, [ab, cd, ef]);

            long[] ids = [.. component.SelectMany(item => item.LocationIds).Distinct().OrderBy(id => id)];
            CollectionAssert.AreEqual(new long[] { 1, 2, 3, 4, 5, 6 }, ids, "the chain reaches the third group through the second");
            Assert.IsTrue(AutoPolygonizeSelection.MaxOverlapResubmitRound > 2, "groups of groups of groups are not cut off at the second level");
        }

        [TestMethod]
        public void OverlappingDifferentCellsAreNotGrouped()
        {
            Polygon left = Square(0, 0, 10);
            Polygon overlap = Square(5, 0, 10);
            OverlapCandidate seed = new([1], 9, 1, left);
            List<OverlapCandidate> pool =
            [
                seed,
                new([2], 10, 1, overlap)
            ];

            List<OverlapCandidate> component = AutoPolygonizeSelection.CollectOverlappingSameCellComponent(seed, pool);
            Assert.AreEqual(1, component.Count);
            Assert.AreEqual(1, component[0].LocationIds[0]);
        }

        [TestMethod]
        public void OrphanProposalIsNotGrouped()
        {
            Polygon left = Square(0, 0, 10);
            Polygon overlap = Square(5, 0, 10);
            OverlapCandidate seed = new([1], null, 1, left);
            List<OverlapCandidate> pool =
            [
                seed,
                new([2], null, 1, overlap)
            ];

            List<OverlapCandidate> component = AutoPolygonizeSelection.CollectOverlappingSameCellComponent(seed, pool);
            Assert.AreEqual(1, component.Count);
        }

        [TestMethod]
        public void OverlapChainIncludesTransitiveSiblings()
        {
            OverlapCandidate a = new([1], 9, 1, Square(0, 0, 10));
            OverlapCandidate b = new([2], 9, 1, Square(8, 0, 10));
            OverlapCandidate c = new([3], 9, 1, Square(16, 0, 10));
            List<OverlapCandidate> component = AutoPolygonizeSelection.CollectOverlappingSameCellComponent(
                a,
                [a, b, c]);
            long[] ids = [.. component.SelectMany(item => item.LocationIds).Distinct().OrderBy(id => id)];
            CollectionAssert.AreEqual(new long[] { 1, 2, 3 }, ids);
        }

        [TestMethod]
        public void NestedContainedSameCellPolygonsFormOneComponent()
        {
            OverlapCandidate outer = new([1], 9, 1, Square(0, 0, 20));
            OverlapCandidate inner = new([2], 9, 1, Square(6, 6, 8));
            List<OverlapCandidate> component = AutoPolygonizeSelection.CollectOverlappingSameCellComponent(
                outer,
                [outer, inner]);
            long[] ids = [.. component.SelectMany(item => item.LocationIds).Distinct().OrderBy(id => id)];
            CollectionAssert.AreEqual(new long[] { 1, 2 }, ids);

            List<OverlapCandidate> fromInner = AutoPolygonizeSelection.CollectOverlappingSameCellComponent(
                inner,
                [outer, inner]);
            long[] fromInnerIds = [.. fromInner.SelectMany(item => item.LocationIds).Distinct().OrderBy(id => id)];
            CollectionAssert.AreEqual(new long[] { 1, 2 }, fromInnerIds);
        }

        [TestMethod]
        public void EdgeTouchingSameCellPolygonsAreNotGrouped()
        {
            OverlapCandidate left = new([1], 9, 1, Square(0, 0, 10));
            OverlapCandidate right = new([2], 9, 1, Square(10, 0, 10));
            List<OverlapCandidate> component = AutoPolygonizeSelection.CollectOverlappingSameCellComponent(
                left,
                [left, right]);
            Assert.AreEqual(1, component.Count);
            Assert.AreEqual(1, component[0].LocationIds[0]);
        }

        [TestMethod]
        public void SurvivorIsMostLinksThenLowestId()
        {
            Assert.AreEqual(2, LocationSiblingMerge.ChooseSurvivorId([(5, 1), (2, 3), (9, 3)]));
            Assert.AreEqual(4, LocationSiblingMerge.ChooseSurvivorId([(7, 2), (4, 2)]));
        }

        [TestMethod]
        public void UniqueNeighborTransferSkipsSharedAndSameSectionIds()
        {
            IReadOnlyList<long> created = LocationSiblingMerge.UniqueNeighborIdsToTransfer(
                survivorLinks: [20],
                groupIds: [1, 2],
                victimLinkSets:
                [
                    [20, 30, 2, 1],
                    [30, 40]
                ]);

            CollectionAssert.AreEqual(new long[] { 30, 40 }, created.ToArray());
        }

        [TestMethod]
        public void GroupPromptSeedsAreThePolygonsAndClicksEachPolygonOnce()
        {
            Polygon small = Square(100, 100, 10);
            Polygon large = Square(0, 0, 40);
            Polygon medium = Square(200, 0, 20);

            CircleSegmentationPrompts.GroupPrompt prompt =
                CircleSegmentationPrompts.CreateGroupPromptFromPolygons([small, large, medium]);

            Assert.AreEqual(3, prompt.Foreground.Count);
            Assert.AreEqual(3, prompt.Seeds.Count);
            Assert.IsTrue(small.Contains(prompt.Foreground[0]));
            Assert.IsTrue(large.Contains(prompt.Foreground[1]));
            Assert.IsTrue(medium.Contains(prompt.Foreground[2]));
            CollectionAssert.AreEqual(large.ExteriorRing, prompt.Seeds[1].Rings![0]);
            Assert.AreEqual(prompt.Foreground[1], prompt.Seeds[1].Center, "a seed's centre is the polygon's interior click");
        }

        [TestMethod]
        public void GroupSeedOfABentPolygonCentresOnAPointInsideIt()
        {
            Polygon bent = new(
            [
                new Vector2(0, 0),
                new Vector2(100, 0),
                new Vector2(100, 30),
                new Vector2(30, 30),
                new Vector2(30, 100),
                new Vector2(0, 100),
                new Vector2(0, 0)
            ]);

            CircleSegmentationPrompts.GroupPrompt prompt = CircleSegmentationPrompts.CreateGroupPromptFromPolygons([bent]);

            Assert.AreEqual(1, prompt.Seeds.Count);
            Assert.IsTrue(bent.Contains(prompt.Seeds[0].Center));
        }

        [TestMethod]
        public void GroupSeedKeepsAPolygonsHoleOpen()
        {
            Polygon ring = Square(0, 0, 100);
            ring.AddInteriorRing([new Vector2(40, 40), new Vector2(60, 40), new Vector2(60, 60), new Vector2(40, 60), new Vector2(40, 40)]);

            CircleSegmentationPrompts.GroupPrompt prompt = CircleSegmentationPrompts.CreateGroupPromptFromPolygons([ring]);

            Assert.AreEqual(2, prompt.Seeds[0].Rings!.Count, "the exterior ring and the hole");
            Assert.IsTrue(ring.Contains(prompt.Seeds[0].Center), "the click is not in the hole");
        }


        [TestMethod]
        public void UnionPolygonsOrsOverlappingRings()
        {
            Polygon left = Square(0, 0, 10);
            Polygon right = Square(5, 0, 10);

            Polygon merged = AutoPolygonizeSelection.UnionPolygons([left, right], new Vector2(2, 5));

            Assert.IsNotNull(merged);
            Assert.IsTrue(merged.Contains(new Vector2(2, 5)));
            Assert.IsTrue(merged.Contains(new Vector2(12, 5)));
            Assert.IsTrue(merged.Area > left.Area);
            Assert.IsTrue(merged.Area > right.Area);
        }

        [TestMethod]
        public void UnionPolygonsReturnsNullForEmptyInput()
        {
            Assert.IsNull(AutoPolygonizeSelection.UnionPolygons(null));
            Assert.IsNull(AutoPolygonizeSelection.UnionPolygons([]));
            Assert.IsNull(AutoPolygonizeSelection.UnionPolygons([null, null]));
        }

        [TestMethod]
        public void UnionPolygonsKeepsSinglePolygon()
        {
            Polygon alone = Square(0, 0, 10);
            Polygon merged = AutoPolygonizeSelection.UnionPolygons([alone], new Vector2(5, 5));
            Assert.AreSame(alone, merged);
        }

        [TestMethod]
        public void MaskOverlayTryOrTakesPixelwiseMax()
        {
            byte[] left = new byte[4];
            left[0] = 200;
            byte[] right = new byte[4];
            right[3] = 180;
            var leftOverlay = new AutoPolygonizeMaskOverlay(
                left, 2, 2, new Geometry.Rectangle(0, 10, 0, 10));
            var rightOverlay = new AutoPolygonizeMaskOverlay(
                right, 2, 2, new Geometry.Rectangle(0, 10, 0, 10));

            AutoPolygonizeMaskOverlay merged = AutoPolygonizeMaskOverlay.TryOr([leftOverlay, rightOverlay]);

            Assert.IsNotNull(merged);
            Assert.IsTrue(merged.MaskData.Any(value => value >= 180));
            Assert.IsTrue(merged.MaskData.Count(value => value >= 128) >= 2);
        }

        [TestMethod]
        public void GroupPromptRejectsEmptyInput()
        {
            Assert.AreEqual(0, CircleSegmentationPrompts.CreateGroupPromptFromPolygons(null).Foreground.Count);
            Assert.AreEqual(0, CircleSegmentationPrompts.CreateGroupPromptFromPolygons([]).Seeds.Count);
        }

        private static (long Ticket, IReadOnlyCollection<long> LocationIds) Published(long ticket, params long[] ids) =>
            (ticket, ids);

        [TestMethod]
        public void OlderRequestIsSupersededByNewerPublishedOneSharingALocation()
        {
            Assert.IsTrue(RequestSupersession.IsSuperseded(5, new long[] { 1, 2 }, [Published(9, 2, 3)]));
        }

        [TestMethod]
        public void SupersessionDoesNotDependOnHowManyLocationsEachRequestCovers()
        {
            Assert.IsTrue(RequestSupersession.IsSuperseded(5, new long[] { 1, 2, 3, 4 }, [Published(9, 1)]));
            Assert.IsFalse(RequestSupersession.IsSuperseded(9, new long[] { 1 }, [Published(5, 1, 2, 3, 4)]));
        }

        [TestMethod]
        public void NewerRequestIsNeverSupersededByOlderPublishedOne()
        {
            Assert.IsFalse(RequestSupersession.IsSuperseded(9, new long[] { 1, 2 }, [Published(5, 1, 2)]));
        }

        [TestMethod]
        public void RequestsOverNoSharedLocationDoNotSupersedeEachOther()
        {
            Assert.IsFalse(RequestSupersession.IsSuperseded(5, new long[] { 1, 2 }, [Published(9, 3, 4)]));
        }

        [TestMethod]
        public void UntrackedProposalsAreNeverSupersededAndNeverSupersede()
        {
            Assert.IsFalse(RequestSupersession.IsSuperseded(
                RequestSupersession.Untracked, new long[] { 1 }, [Published(9, 1)]));
            Assert.IsFalse(RequestSupersession.IsSuperseded(
                5, new long[] { 1 }, [Published(RequestSupersession.Untracked, 1)]));
        }

        [TestMethod]
        public void AnnotateScopeDoesNotGrantReviewAccess()
        {
            string token = CreateUnsignedJwt("{\"scope\":\"openid Viking.Annotation RC2.annotate\"}");
            Assert.IsFalse(VolumeAccessRoles.TokenGrantsReviewAccess(token, "RC2"));
        }

        [TestMethod]
        public void ReviewAndAdminScopesGrantReviewAccess()
        {
            string review = CreateUnsignedJwt("{\"scope\":\"openid Viking.Annotation RC2.review\"}");
            string admin = CreateUnsignedJwt("{\"scope\":\"openid Viking.Annotation RC2.admin\"}");
            Assert.IsTrue(VolumeAccessRoles.TokenGrantsReviewAccess(review, "RC2"));
            Assert.IsTrue(VolumeAccessRoles.TokenGrantsReviewAccess(admin, "RC2"));
        }

        [TestMethod]
        public void AnnotationServerNameScopeStillGrantsReview_WhenDisplayNameDiffers()
        {
            // Login scopes use AnnotationServerName; HasReviewAccess used to strip only IdentityVolumeName.
            string token = CreateUnsignedJwt(
                "{\"scope\":\"openid Viking.Annotation RC1-Annotate.review\"}");
            Assert.IsTrue(VolumeAccessRoles.TokenGrantsReviewAccess(token, "RC1-Annotate"));
            Assert.IsTrue(VolumeAccessRoles.TokenGrantsReviewAccess(token, "Rabbit Retina"));
            Assert.IsTrue(VolumeAccessRoles.IsReviewClassRole("RC1-Annotate.review"));
            Assert.IsFalse(VolumeAccessRoles.IsReviewClassRole("RC1-Annotate.annotate"));
        }

        [TestMethod]
        public void RoleClaimReviewGrantsReviewAccess()
        {
            string token = CreateUnsignedJwt("{\"role\":\"Review\"}");
            Assert.IsTrue(VolumeAccessRoles.TokenGrantsReviewAccess(token, "RC2"));
        }

        [TestMethod]
        public void MissingTokenDoesNotGrantReviewAccess()
        {
            Assert.IsFalse(VolumeAccessRoles.TokenGrantsReviewAccess(null, "RC2"));
            Assert.IsFalse(VolumeAccessRoles.TokenGrantsReviewAccess("", "RC2"));
        }

        [TestMethod]
        public void OnlyHotkeyStartedPlacementLeavesPenMode()
        {
            Assert.IsFalse(PlacementInput.UsePenStroke(penMode: true, startedByHotkey: true));
            Assert.IsTrue(PlacementInput.UsePenStroke(penMode: true, startedByHotkey: false));
            Assert.IsFalse(PlacementInput.UsePenStroke(penMode: false, startedByHotkey: true));
            Assert.IsFalse(PlacementInput.UsePenStroke(penMode: false, startedByHotkey: false));
        }

        [TestMethod]
        public void SubtractLeavesProposalUnchangedWhenExistingDoesNotOverlap()
        {
            Polygon proposed = Square(0, 0, 10);
            Polygon far = Square(100, 0, 10);

            Polygon result = AutoPolygonizeSelection.SubtractOverlappingPolygons(
                proposed,
                [far],
                new Vector2(5, 5));

            Assert.AreSame(proposed, result);
        }

        /// <summary>
        /// A subtraction that leaves a hole pinched at a vertex, which <see cref="Polygon"/> cannot hold, is skipped. It does not
        /// count as the outline being covered, which refused an edit as "entirely inside" a cell whose only annotation on the
        /// section was a small circle in one of the outline's holes (Becca, RC1 cell 8891 z 204).
        /// </summary>
        [TestMethod]
        public void SubtractLeavingAPinchedHoleIsSkippedNotCovered()
        {
            Polygon proposed = Square(0, 0, 100);
            Polygon left = new([new Vector2(20, 20), new Vector2(50, 50), new Vector2(20, 80), new Vector2(20, 20)]);
            Polygon right = new([new Vector2(80, 20), new Vector2(80, 80), new Vector2(50, 50), new Vector2(80, 20)]);

            Polygon result = AutoPolygonizeSelection.SubtractOverlappingPolygons(proposed, [left, right]);

            Assert.IsNotNull(result, "the outline is not covered");
            Assert.AreEqual(1, result.InteriorRings.Count, "the first cut is kept; the one that would pinch the hole is skipped");
            Assert.IsTrue(result.Contains(new Vector2(70, 50)));
        }

        [TestMethod]
        public void SubtractIgnoresBoundaryOnlyTouch()
        {
            Polygon proposed = Square(0, 0, 10);
            Polygon touching = Square(10, 0, 10);

            Polygon result = AutoPolygonizeSelection.SubtractOverlappingPolygons(
                proposed,
                [touching],
                new Vector2(5, 5));

            Assert.IsNotNull(result);
            Assert.IsTrue(result.Contains(new Vector2(5, 5)));
            Assert.AreEqual(proposed.Area, result.Area, 1e-2);
        }

        [TestMethod]
        public void SubtractDoesNotCutOffAGreenPoint()
        {
            Polygon proposed = Square(0, 0, 10);
            Polygon neighbor = Square(6, 0, 10);
            Vector2 green = new(8, 5);

            Polygon unprotected = AutoPolygonizeSelection.SubtractOverlappingPolygons(proposed, [neighbor], new Vector2(2, 5));
            Assert.IsFalse(unprotected.Covers(green), "Precondition: the plain carve removes the point.");

            Polygon result = AutoPolygonizeSelection.SubtractOverlappingPolygons(
                proposed, [neighbor], new Vector2(2, 5), [green]);

            Assert.IsTrue(result.Covers(green));
        }

        [TestMethod]
        public void SubtractStillCarvesWhereNoGreenPointIsAffected()
        {
            Polygon proposed = Square(0, 0, 10);
            Polygon neighbor = Square(6, 0, 10);

            Polygon result = AutoPolygonizeSelection.SubtractOverlappingPolygons(
                proposed, [neighbor], new Vector2(2, 5), [new Vector2(2, 5)]);

            Assert.IsFalse(result.Covers(new Vector2(8, 5)));
            Assert.IsTrue(result.Covers(new Vector2(2, 5)));
        }

        [TestMethod]
        public void SubtractKeepsTheGreenPointOnTheOtherSideOfASplit()
        {
            // A bar across the middle splits the square; the keep point picks the left part, the green point is in the right.
            Polygon proposed = Square(0, 0, 10);
            Polygon bar = new([new Vector2(4, -1), new Vector2(6, -1), new Vector2(6, 11), new Vector2(4, 11), new Vector2(4, -1)]);
            Vector2 green = new(8, 5);

            Polygon result = AutoPolygonizeSelection.SubtractOverlappingPolygons(
                proposed, [bar], new Vector2(2, 5), [green]);

            Assert.IsTrue(result.Covers(green));
        }

        [TestMethod]
        public void SimplifyProposalKeepsAGreenPointAtASpike()
        {
            // A thin spike that Douglas-Peucker at this tolerance shaves off; the green point sits in its tip.
            Polygon spiky = new([
                new Vector2(0, 0), new Vector2(50, 0), new Vector2(50, 20), new Vector2(51, 20), new Vector2(51, 60),
                new Vector2(52, 20), new Vector2(100, 20), new Vector2(100, 100), new Vector2(0, 100), new Vector2(0, 0)]);
            Vector2 green = new(51, 55);
            Assert.IsTrue(spiky.Covers(green) || spiky.Contains(green), "Precondition: the tip is inside the input.");

            Polygon result = AutoPolygonizeSelection.SimplifyProposal(spiky, 30, [green]);

            Assert.IsTrue(result.Covers(green));
        }

        [TestMethod]
        public void SimplifyForSaveKeepsAGreenPointAtASpike()
        {
            Polygon spiky = new([
                new Vector2(0, 0), new Vector2(50, 0), new Vector2(50, 20), new Vector2(51, 20), new Vector2(51, 60),
                new Vector2(52, 20), new Vector2(100, 20), new Vector2(100, 100), new Vector2(0, 100), new Vector2(0, 0)]);
            Vector2 green = new(51, 55);

            Polygon result = AutoPolygonizeSelection.SimplifyForSave(spiky, [green]);

            Assert.IsTrue(result.Covers(green));
        }

        [TestMethod]
        public void FitMinErrorCurvePolygonKeepsAGreenPointAtASpike()
        {
            // A thin spike that the min-error curve fit at a large tolerance would remove; the green point sits in its tip.
            // FitMinErrorCurvePolygon retries at smaller tolerances (÷2 each time) until it keeps all required points.
            Polygon spiky = new([
                new Vector2(0, 0), new Vector2(50, 0), new Vector2(50, 20), new Vector2(51, 20), new Vector2(51, 60),
                new Vector2(52, 20), new Vector2(100, 20), new Vector2(100, 100), new Vector2(0, 100), new Vector2(0, 0)]);
            Vector2 green = new(51, 55);
            Assert.IsTrue(spiky.Covers(green) || spiky.Contains(green), "Precondition: the tip is inside the input.");

            Polygon result = AutoPolygonizeSelection.FitMinErrorCurvePolygon(spiky, 30, [green]);

            Assert.IsTrue(result.Covers(green));
        }

        /// <summary>
        /// A spike of height 1 sits in a 10×10 square. At <c>tolerance = 3</c> the DP stage
        /// (half-budget = 1.5) erases the spike, losing the green point; at <c>tolerance/2 = 1.5</c>
        /// (DP stage = 0.75) the spike survives. <c>SimplifyProposal</c> must retry and return a
        /// result that matches what the half-tolerance simplification produces directly (not the unchanged
        /// original polygon). The <c>TotalUniqueVertices</c> comparison catches a mutant that removes
        /// the retry and falls back to the original.
        /// </summary>
        [TestMethod]
        public void SimplifyProposalRetriesWhenFirstAttemptLosesAGreenPoint()
        {
            // Spike: base from (5,0) to (6,0), tip at (5.5,-1). The DP half-budget at tolerance=3 is 1.5 > 1,
            // so the first attempt removes the spike. At tolerance/2=1.5, DP half-budget=0.75 < 1, tip kept.
            Polygon polygon = new([
                new Vector2(0, 0), new Vector2(5, 0), new Vector2(5.5, 0), new Vector2(5.5, -1),
                new Vector2(6, 0), new Vector2(10, 0), new Vector2(10, 10), new Vector2(0, 10),
                new Vector2(0, 0)]);
            Vector2 green = new(5.5, -0.9);
            Assert.IsTrue(polygon.Covers(green) || polygon.Contains(green), "Precondition: green is inside the spike.");

            // Without mustContain, the first (tolerant) attempt is accepted even though it removes the spike.
            Polygon withoutGreen = AutoPolygonizeSelection.SimplifyProposal(polygon, 3.0)!;
            Assert.IsFalse(withoutGreen.Covers(green), "Precondition: tolerance=3 removes the spike.");

            // The expected result is what a direct call at half tolerance produces (attempt 1 of the retry loop).
            Polygon expectedHalfTolerance = AutoPolygonizeSelection.SimplifyProposal(polygon, 1.5)!;
            Assert.IsTrue(expectedHalfTolerance.Covers(green), "Precondition: half-tolerance keeps the spike.");
            // The half-tolerance result differs from the original in vertex count (the Catmull-Rom step may
            // add or remove control points vs the original ring). This distinguishes a successful retry from
            // a broken loop that falls back to the unmodified original polygon.
            Assert.AreNotEqual(polygon.TotalUniqueVertices, expectedHalfTolerance.TotalUniqueVertices,
                "Precondition: half-tolerance simplification must change the vertex count so the mutant is detectable.");

            // With mustContain, the method must retry at half tolerance and return that result, not the original.
            Polygon result = AutoPolygonizeSelection.SimplifyProposal(polygon, 3.0, [green])!;

            Assert.IsTrue(result.Covers(green), "After retrying at half tolerance the spike is preserved.");
            Assert.AreEqual(expectedHalfTolerance.TotalUniqueVertices, result.TotalUniqueVertices,
                $"The retry result ({result.TotalUniqueVertices} verts) should match the half-tolerance simplification " +
                $"({expectedHalfTolerance.TotalUniqueVertices} verts), not the original ({polygon.TotalUniqueVertices} verts).");
        }

        [TestMethod]
        public void KeepsCoveredPointsIgnoresPointsTheOriginalNeverCovered()
        {
            Polygon original = Square(0, 0, 10);
            Polygon smaller = Square(0, 0, 5);

            Assert.IsTrue(AutoPolygonizeSelection.KeepsCoveredPoints(original, smaller, [new Vector2(50, 50)]));
            Assert.IsFalse(AutoPolygonizeSelection.KeepsCoveredPoints(original, smaller, [new Vector2(8, 8)]));
            Assert.IsFalse(AutoPolygonizeSelection.KeepsCoveredPoints(original, null, [new Vector2(8, 8)]));
        }

        [TestMethod]
        public void SubtractPartialOverlapRemovesExistingArea()
        {
            Polygon proposed = Square(0, 0, 10);
            Polygon overlap = Square(5, 0, 10);

            Polygon result = AutoPolygonizeSelection.SubtractOverlappingPolygons(
                proposed,
                [overlap],
                new Vector2(2, 5));

            Assert.IsNotNull(result);
            Assert.IsTrue(result.Contains(new Vector2(2, 5)));
            Assert.IsFalse(result.Contains(new Vector2(7, 5)));
            Assert.IsTrue(result.Area < proposed.Area);
        }

        [TestMethod]
        public void SubtractContainedExistingBecomesInteriorHole()
        {
            Polygon proposed = Square(0, 0, 20);
            Polygon inside = Square(6, 6, 8);

            Polygon result = AutoPolygonizeSelection.SubtractOverlappingPolygons(
                proposed,
                [inside],
                new Vector2(1, 1));

            Assert.IsNotNull(result);
            Assert.IsTrue(result.HasInteriorRings);
            Assert.IsTrue(result.Contains(new Vector2(1, 1)));
            Assert.IsFalse(result.Contains(new Vector2(10, 10)));
        }

        [TestMethod]
        public void SubtractReturnsNullWhenExistingCoversProposal()
        {
            Polygon proposed = Square(0, 0, 10);
            Polygon cover = Square(-1, -1, 20);

            Polygon result = AutoPolygonizeSelection.SubtractOverlappingPolygons(
                proposed,
                [cover],
                new Vector2(5, 5));

            Assert.IsNull(result);
        }

        [TestMethod]
        public void SubtractSplitKeepsPartContainingKeepPoint()
        {
            Polygon proposed = Square(0, 0, 20);
            Polygon cutter = new(
            [
                new Vector2(8, -1),
                new Vector2(12, -1),
                new Vector2(12, 21),
                new Vector2(8, 21),
                new Vector2(8, -1)
            ]);

            Polygon left = AutoPolygonizeSelection.SubtractOverlappingPolygons(
                proposed,
                [cutter],
                new Vector2(2, 10));
            Polygon right = AutoPolygonizeSelection.SubtractOverlappingPolygons(
                proposed,
                [cutter],
                new Vector2(16, 10));

            Assert.IsNotNull(left);
            Assert.IsNotNull(right);
            Assert.IsTrue(left.Contains(new Vector2(2, 10)));
            Assert.IsFalse(left.Contains(new Vector2(16, 10)));
            Assert.IsTrue(right.Contains(new Vector2(16, 10)));
            Assert.IsFalse(right.Contains(new Vector2(2, 10)));
        }

        [TestMethod]
        public void TryGetVolumePolygonAcceptsPolygonAndCurvePolygonOnly()
        {
            LocationObj polygon = new();
            polygon.TypeCode = LocationType.POLYGON;
            polygon.MosaicShape = Square(0, 0, 10).ToSqlGeometry();

            LocationObj curve = new();
            curve.TypeCode = LocationType.CURVEPOLYGON;
            curve.MosaicShape = Square(20, 0, 10).ToSqlGeometry();

            LocationObj circle = new();
            circle.TypeCode = LocationType.CIRCLE;
            circle.MosaicShape = Square(40, 0, 10).ToSqlGeometry();

            Assert.IsTrue(AutoPolygonizeSelection.TryGetVolumePolygon(polygon, Identity, out Polygon? fromPolygon));
            Assert.IsNotNull(fromPolygon);
            Assert.IsTrue(fromPolygon.Contains(new Vector2(5, 5)));

            Assert.IsTrue(AutoPolygonizeSelection.TryGetVolumePolygon(curve, Identity, out Polygon? fromCurve));
            Assert.IsNotNull(fromCurve);

            Assert.IsFalse(AutoPolygonizeSelection.TryGetVolumePolygon(circle, Identity, out _));
        }

        [TestMethod]
        public void CollectOverlappingExistingPolygonsSkipsCirclesAndNonOverlapping()
        {
            LocationObj overlap = new();
            overlap.TypeCode = LocationType.POLYGON;
            overlap.MosaicShape = Square(5, 0, 10).ToSqlGeometry();

            LocationObj far = new();
            far.TypeCode = LocationType.POLYGON;
            far.MosaicShape = Square(100, 0, 10).ToSqlGeometry();

            LocationObj circle = new();
            circle.TypeCode = LocationType.CIRCLE;
            circle.MosaicShape = Square(0, 0, 10).ToSqlGeometry();

            List<Polygon> collected = AutoPolygonizeSelection.CollectOverlappingExistingPolygons(
                [overlap, far, circle],
                Square(0, 0, 10),
                Identity);

            Assert.AreEqual(1, collected.Count);
            Assert.IsTrue(collected[0].Contains(new Vector2(7, 5)));
        }

        [TestMethod]
        public void CollectOverlappingExistingPolygonsSkipsSameParentSiblings()
        {
            LocationObj sibling = new();
            sibling.TypeCode = LocationType.POLYGON;
            sibling.MosaicShape = Square(5, 0, 10).ToSqlGeometry();

            List<Polygon> carved = AutoPolygonizeSelection.CollectOverlappingExistingPolygons(
                [sibling],
                Square(0, 0, 10),
                Identity,
                excludeParentId: 0);
            Assert.AreEqual(0, carved.Count);

            List<Polygon> otherCell = AutoPolygonizeSelection.CollectOverlappingExistingPolygons(
                [sibling],
                Square(0, 0, 10),
                Identity,
                excludeParentId: 9,
                structureParentLookup: _ => null);
            Assert.AreEqual(1, otherCell.Count);
        }

        [TestMethod]
        public void CollectOverlappingExistingPolygonsSkipsChildAndParentStructuresButKeepsOtherCells()
        {
            // The annotation is in structure 0 (LocationObj.ParentID is read only and defaults to 0).
            LocationObj annotation = new() { TypeCode = LocationType.POLYGON };
            annotation.MosaicShape = Square(5, 0, 10).ToSqlGeometry();
            Polygon proposed = Square(0, 0, 10);

            static long? Child(long id) => id == 0 ? 9 : null;
            static long? Grandchild(long id) => id switch { 0 => 5, 5 => 9, _ => null };

            Assert.AreEqual(0, AutoPolygonizeSelection.CollectOverlappingExistingPolygons(
                [annotation], proposed, Identity, excludeParentId: 9, structureParentLookup: Child).Count, "a child of the proposal's structure");
            Assert.AreEqual(0, AutoPolygonizeSelection.CollectOverlappingExistingPolygons(
                [annotation], proposed, Identity, excludeParentId: 9, structureParentLookup: Grandchild).Count, "a grandchild of it");
            Assert.AreEqual(1, AutoPolygonizeSelection.CollectOverlappingExistingPolygons(
                [annotation], proposed, Identity, excludeParentId: 7, structureParentLookup: Child).Count, "an unrelated structure is still subtracted");

            // Now the annotation is the parent: the proposal is in structure 3, whose parent is 0.
            static long? ProposalIsChildOfAnnotation(long id) => id == 3 ? 0 : null;
            Assert.AreEqual(0, AutoPolygonizeSelection.CollectOverlappingExistingPolygons(
                [annotation], proposed, Identity, excludeParentId: 3, structureParentLookup: ProposalIsChildOfAnnotation).Count, "the parent is not subtracted from its child");
        }

        [TestMethod]
        public void IsRelatedStructureWalksTheParentChainBothWays()
        {
            static long? Parent(long id) => id switch { 5 => 9, 6 => 5, _ => null };

            Assert.IsTrue(AutoPolygonizeSelection.IsRelatedStructure(9, 9, Parent));
            Assert.IsTrue(AutoPolygonizeSelection.IsRelatedStructure(5, 9, Parent), "a child");
            Assert.IsTrue(AutoPolygonizeSelection.IsRelatedStructure(6, 9, Parent), "a grandchild");
            Assert.IsTrue(AutoPolygonizeSelection.IsRelatedStructure(9, 5, Parent), "a parent");
            Assert.IsTrue(AutoPolygonizeSelection.IsRelatedStructure(9, 6, Parent), "a grandparent");
            Assert.IsFalse(AutoPolygonizeSelection.IsRelatedStructure(7, 9, Parent));
            Assert.IsFalse(AutoPolygonizeSelection.IsRelatedStructure(null, 9, Parent));
        }

        [TestMethod]
        public void CollectSavedSameCellPolygonCandidatesSkipsCircles()
        {
            LocationObj polygon = new();
            polygon.TypeCode = LocationType.POLYGON;
            polygon.MosaicShape = Square(0, 0, 10).ToSqlGeometry();

            LocationObj circle = new();
            circle.TypeCode = LocationType.CIRCLE;
            circle.MosaicShape = Square(0, 0, 10).ToSqlGeometry();

            List<OverlapCandidate> saved = AutoPolygonizeSelection.CollectSavedSameCellPolygonCandidates(
                [polygon, circle],
                parentId: 0,
                sectionNumber: 0,
                excludeLocationIds: null,
                transform: Identity);

            Assert.AreEqual(1, saved.Count);
            Assert.IsTrue(saved[0].Polygon.Contains(new Vector2(5, 5)));
        }

        [TestMethod]
        public void CollectOverlappingSameCellComponentsFindsNestedAndChainGroups()
        {
            OverlapCandidate outer = new([1], 9, 1, Square(0, 0, 20));
            OverlapCandidate inner = new([2], 9, 1, Square(6, 6, 8));
            OverlapCandidate chainA = new([3], 9, 1, Square(30, 0, 10));
            OverlapCandidate chainB = new([4], 9, 1, Square(38, 0, 10));
            OverlapCandidate lone = new([5], 9, 1, Square(100, 0, 10));

            List<List<OverlapCandidate>> components = AutoPolygonizeSelection.CollectOverlappingSameCellComponents(
                [outer, inner, chainA, chainB, lone]);

            Assert.AreEqual(2, components.Count);
            HashSet<long>[] idSets =
            [
                [.. components[0].SelectMany(item => item.LocationIds)],
                [.. components[1].SelectMany(item => item.LocationIds)]
            ];
            Assert.IsTrue(idSets.Any(ids => ids.SetEquals([1, 2])));
            Assert.IsTrue(idSets.Any(ids => ids.SetEquals([3, 4])));
        }

        private static string CreateUnsignedJwt(string payloadJson)
        {
            return $"{ToBase64Url("{}")}.{ToBase64Url(payloadJson)}.sig";
        }

        private static string ToBase64Url(string value)
        {
            string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
            return encoded.TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        private static Polygon Square(double left, double bottom, double size)
        {
            return new(
            [
                new Vector2(left, bottom),
                new Vector2(left + size, bottom),
                new Vector2(left + size, bottom + size),
                new Vector2(left, bottom + size),
                new Vector2(left, bottom)
            ]);
        }

        /// <summary>Closed regular n-gon centered at the origin. Used to contrast Smooth() vertex growth.</summary>
        private static Polygon CreateRegularPolygon(int sides, double radius)
        {
            Vector2[] ring = new Vector2[sides + 1];
            for (int i = 0; i < sides; i++)
            {
                double angle = 2.0 * Math.PI * i / sides;
                ring[i] = new Vector2(radius * Math.Cos(angle), radius * Math.Sin(angle));
            }

            ring[sides] = ring[0];
            return new Polygon(ring);
        }
    }
}
