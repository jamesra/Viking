using AnnotationService.Types;
using Geometry;
using Microsoft.SqlServer.Types;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Windows.Forms;
using Viking.Common;
using VikingXNA;
using System.Reflection;
using System.Runtime.Serialization;
using WebAnnotation;
using WebAnnotation.UI;
using WebAnnotation.UI.Actions;
using WebAnnotation.View;
using WebAnnotationTests.Commands;
using WebAnnotationModel;
using GridVector2 = Geometry.Vector2;

namespace WebAnnotationTests.View
{
    /// <summary>
    /// Pins the predicate that <see cref="AnnotationOverlay.FindVisibleLocations"/> applies: null entries, entries
    /// whose parent structure has not yet loaded, and entries that report themselves invisible in the scene are all
    /// excluded; a location with a loaded parent and a true <see cref="LocationCanvasView.IsVisible"/> is kept.
    /// <para>
    /// The method is used at both the current-section and adjacent-section call sites, so the test covers
    /// both uses after the near-duplicate <c>FindVisibleAdjacentLocations</c> was removed (category 1).
    /// </para>
    /// </summary>
    [TestClass]
    public class FindVisibleLocationsTests
    {
        [TestInitialize]
        public void EnsureGlobalCanInitialize() =>
            SegmentationServiceSessionTests.EnsureVolumeCachePathAvailable();

        [TestCleanup]
        public void RestoreParentLookup() => LocationObj.ParentLookup = LocationObj.DefaultParentLookup;

        [TestMethod]
        public void NullEntriesAreExcluded()
        {
            // A backing collection can carry null slots; the renderer must never receive them.
            SetupParentLookup();
            StubLocationView present = VisibleWithParent(id: 1);

            List<LocationCanvasView> result = AnnotationOverlay.FindVisibleLocations(
                new LocationCanvasView?[] { null, present }!, scene: null!);

            CollectionAssert.AreEqual(new[] { present }, result);
        }

        [TestMethod]
        public void LocationsWhoseParentStructureIsNotLoadedAreExcluded()
        {
            // When the structure store has not yet returned the parent (ParentID has no matching object), Parent is
            // null and the location must be skipped so the renderer does not throw on a null structure lookup.
            LocationObj.ParentLookup = _ => null!;
            StubLocationView noParent = new(new LocationObj(new Location { ID = 2 }), visible: true);

            List<LocationCanvasView> result = AnnotationOverlay.FindVisibleLocations(
                [noParent], scene: null!);

            Assert.AreEqual(0, result.Count, "a location with no parent must be excluded");
        }

        [TestMethod]
        public void LocationsNotVisibleInTheSceneAreExcluded()
        {
            // IsVisible encodes size and bounds culling; invisible locations must not reach the renderer.
            SetupParentLookup();
            StubLocationView invisible = VisibleWithParent(id: 3, visible: false);
            StubLocationView visible   = VisibleWithParent(id: 4, visible: true);

            List<LocationCanvasView> result = AnnotationOverlay.FindVisibleLocations(
                [invisible, visible], scene: null!);

            CollectionAssert.AreEqual(new[] { visible }, result);
        }

        [TestMethod]
        public void AllConditionsPassingPreservesOrder()
        {
            // The result is a List built from a Where; order must follow input order.
            // All three parents share one lookup so setting a later view does not evict earlier parents.
            long[] ids = [10, 11, 12];
            LocationObj.ParentLookup = lookupId =>
            {
                // Any lookup ID whose parent (lookupId - 1000) is in our set is valid.
                long locationId = lookupId - 1000;
                return System.Array.IndexOf(ids, locationId) >= 0
                    ? MakeStructure(lookupId)
                    : null!;
            };

            StubLocationView a = MakeView(10, visible: true);
            StubLocationView b = MakeView(11, visible: true);
            StubLocationView c = MakeView(12, visible: true);

            List<LocationCanvasView> result = AnnotationOverlay.FindVisibleLocations(
                [a, b, c], scene: null!);

            CollectionAssert.AreEqual(new[] { a, b, c }, result);
        }

        // ---- helpers -----------------------------------------------------------

        /// <summary>
        /// Points <see cref="LocationObj.ParentLookup"/> at a simple in-memory factory that returns a
        /// <see cref="StructureObj"/> with its <c>_Type</c> field pre-filled so the getter skips
        /// <c>Store.StructureTypes</c> (which requires a WCF service configuration). Without the pre-fill,
        /// <see cref="StructureObj.Type"/> triggers WCF store initialisation and throws in tests.
        /// </summary>
        private static void SetupParentLookup() =>
            LocationObj.ParentLookup = id => MakeStructure(id);

        private static StubLocationView VisibleWithParent(long id, bool visible = true)
        {
            long parentId = id + 1000;
            LocationObj.ParentLookup = lookupId =>
                lookupId == parentId ? MakeStructure(parentId) : null!;
            return MakeView(id, visible);
        }

        /// <summary>Creates a view whose parent ID is <c>id + 1000</c> without changing the lookup.</summary>
        private static StubLocationView MakeView(long id, bool visible) =>
            new(new LocationObj(new Location { ID = id, ParentID = id + 1000 }), visible);

        /// <summary>
        /// Creates a <see cref="StructureObj"/> with its private <c>_Type</c> field set to a stub so
        /// <see cref="StructureObj.Type"/> never reaches <c>Store.StructureTypes</c> (which requires a WCF
        /// endpoint that is absent in tests).
        /// </summary>
        private static StructureObj MakeStructure(long id)
        {
            StructureObj struc = new(new Structure { ID = id, TypeID = 1 });
            StructureTypeObj typeStub = (StructureTypeObj)FormatterServices.GetUninitializedObject(typeof(StructureTypeObj));
            FieldInfo? typeField = typeof(StructureObj).GetField("_Type", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(typeField, "StructureObj._Type field must exist for test setup");
            typeField.SetValue(struc, typeStub);
            return struc;
        }

        // ---- stub --------------------------------------------------------------

        /// <summary>
        /// A minimal <see cref="LocationCanvasView"/> that exposes a configurable <see cref="IsVisible"/>
        /// return value and skips all geometry construction.  All drawing and hit-test members throw
        /// <see cref="System.NotSupportedException"/> because the test never calls them.
        /// </summary>
        private sealed class StubLocationView(LocationObj obj, bool visible) : LocationCanvasView(obj)
        {
            public override bool IsVisible(Scene scene) => visible;

            public override SqlGeometry VolumeShapeAsRendered =>
                throw new System.NotSupportedException();

            public override LocationAction GetMouseClickActionForPositionOnAnnotation(
                GridVector2 WorldPosition, int VisibleSectionNumber, Keys ModifierKeys, out long LocationID)
                => throw new System.NotSupportedException();

            public override LocationAction GetPenContactActionForPositionOnAnnotation(
                GridVector2 WorldPosition, int VisibleSectionNumber, Keys ModifierKeys, out long LocationID)
                => throw new System.NotSupportedException();

            public override List<IAction> GetPenActionsForShapeAnnotation(
                Path path, IReadOnlyList<InteractionLogEvent> interaction_log, int VisibleSectionNumber)
                => throw new System.NotSupportedException();

            public override ICollection<long> OverlappedLinks
            {
                protected get => throw new System.NotSupportedException();
                set => throw new System.NotSupportedException();
            }

            public override Rectangle BoundingBox => throw new System.NotSupportedException();
            public override HelpEntry[] Help => throw new System.NotSupportedException();

            public override double DistanceFromCenterNormalized(GridVector2 Position) =>
                throw new System.NotSupportedException();
        }
    }
}
