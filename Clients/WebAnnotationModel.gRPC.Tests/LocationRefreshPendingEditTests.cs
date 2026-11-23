using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Geometry;
using Google.Protobuf.WellKnownTypes;
using NUnit.Framework;
using Viking.AnnotationServiceTypes.gRPC.V1;
using Viking.AnnotationServiceTypes.gRPC.V1.Protos;
using Viking.AnnotationServiceTypes.Interfaces;
using WebAnnotationModel.gRPC.Converters;
using WebAnnotationModel.Objects;
using CoordinateSpace = Viking.gRPC.Geometry.V1.CoordinateSpace;

namespace WebAnnotationModel.gRPC.Tests
{
    /// <summary>
    /// Pins how <see cref="LocationServerToClientUpdater"/> treats a cached location with unsaved local edits, as
    /// <see cref="StructureRefreshPendingEditTests"/> does for structures (decision D-StructureRefreshPendingEdit): an
    /// edited field keeps the user's value, the rest take the server's, and the queued DBAction is left as it was. The
    /// shape fields count as one: an edit to any of them keeps the whole geometry. Runs without a server.
    /// </summary>
    [TestFixture]
    public class LocationRefreshPendingEditTests
    {
        private const string CachedSquare = "POLYGON ((0 0, 10 0, 10 10, 0 10, 0 0))";
        private const string UserSquare = "POLYGON ((0 0, 15 0, 15 15, 0 15, 0 0))";
        private const string ServerSquare = "POLYGON ((0 0, 20 0, 20 20, 0 20, 0 0))";

        private readonly LocationServerToClientUpdater _updater = new LocationServerToClientUpdater();

        private static LocationObj CachedLocation()
        {
            var obj = new LocationObj(5, 2)
            {
                TypeCode = LocationType.POLYGON,
                MosaicShape = CachedSquare.ParseWKT(),
                VolumeShape = CachedSquare.ParseWKT(),
                Width = 1,
                Terminal = false,
                OffEdge = false,
            };
            obj.DBAction = DBACTION.NONE;
            return obj;
        }

        private static Location ServerLocation() =>
            new Location
            {
                Id = 5,
                ParentId = 2,
                MosaicGeometry = ServerSquare.ParseWKT().ToShape(LocationType.POLYGON, CoordinateSpace.Mosaic, null),
                VolumeGeometry = ServerSquare.ParseWKT().ToShape(LocationType.POLYGON, CoordinateSpace.Volume, null),
                Terminal = true,
                OffEdge = true,
                Username = "other user",
                LastModified = Timestamp.FromDateTime(ServerModified),
            };

        private static readonly DateTime ServerModified = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);

        private static double MosaicWidth(LocationObj obj) => obj.MosaicShape.BoundingBox.Width;
        private static double VolumeWidth(LocationObj obj) => obj.VolumeShape.BoundingBox.Width;

        [Test]
        public async Task LocallyEditedOffEdge_Refresh_KeepsOffEdgeAndAppliesTheRest()
        {
            LocationObj obj = CachedLocation();
            obj.OffEdge = true;
            obj.OffEdge = false;
            Location server = ServerLocation();
            server.Links.Add(77);

            bool changed = await _updater.Update(obj, server);

            Assert.That(changed, Is.True);
            Assert.That(obj.OffEdge, Is.False);
            Assert.That(obj.Terminal, Is.True);
            Assert.That(MosaicWidth(obj), Is.EqualTo(20).Within(1e-9));
            Assert.That(VolumeWidth(obj), Is.EqualTo(20).Within(1e-9));
            Assert.That(obj.Links, Does.Contain(77L), "links always take the server's value");
            Assert.That(obj.Username, Is.EqualTo("other user"));
            Assert.That(obj.LastModified, Is.EqualTo(default(DateTime)), "a row merged in part is not stamped as current");
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.UPDATE), "the user's edit is still queued for Save");
        }

        [Test]
        public async Task LocallyEditedTerminal_Refresh_KeepsTerminal()
        {
            LocationObj obj = CachedLocation();
            obj.Terminal = true;
            obj.Terminal = false;

            await _updater.Update(obj, ServerLocation());

            Assert.That(obj.Terminal, Is.False);
            Assert.That(obj.OffEdge, Is.True);
            Assert.That(obj.LastModified, Is.EqualTo(default(DateTime)), "a row merged in part is not stamped as current");
        }

        [TestCase(nameof(LocationObj.MosaicShape))]
        [TestCase(nameof(LocationObj.VolumeShape))]
        [TestCase(nameof(LocationObj.TypeCode))]
        [TestCase(nameof(LocationObj.Width))]
        public async Task AnyShapeFieldEdited_Refresh_KeepsTheWholeGeometry(string field)
        {
            LocationObj obj = CachedLocation();
            switch (field)
            {
                case nameof(LocationObj.MosaicShape): obj.MosaicShape = UserSquare.ParseWKT(); break;
                case nameof(LocationObj.VolumeShape): obj.VolumeShape = UserSquare.ParseWKT(); break;
                case nameof(LocationObj.TypeCode): obj.TypeCode = LocationType.CURVEPOLYGON; break;
                case nameof(LocationObj.Width): obj.Width = 4; break;
            }

            await _updater.Update(obj, ServerLocation());

            Assert.That(MosaicWidth(obj), Is.EqualTo(field == nameof(LocationObj.MosaicShape) ? 15 : 10).Within(1e-9));
            Assert.That(VolumeWidth(obj), Is.EqualTo(field == nameof(LocationObj.VolumeShape) ? 15 : 10).Within(1e-9));
            Assert.That(obj.TypeCode, Is.EqualTo(field == nameof(LocationObj.TypeCode) ? LocationType.CURVEPOLYGON : LocationType.POLYGON));
            Assert.That(obj.Width, Is.EqualTo(field == nameof(LocationObj.Width) ? 4 : 1));
            Assert.That(obj.Terminal, Is.True, "fields outside the geometry still take the server's value");
            Assert.That(obj.LastModified, Is.EqualTo(default(DateTime)), "a row merged in part is not stamped as current");
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.UPDATE));
        }

        [Test]
        public async Task EditThenSave_Refresh_OverwritesEveryField()
        {
            LocationObj obj = CachedLocation();
            obj.OffEdge = true;
            obj.MosaicShape = UserSquare.ParseWKT();
            obj.DBAction = DBACTION.NONE; // what the store does once Save succeeds

            await _updater.Update(obj, ServerLocation());

            Assert.That(obj.OffEdge, Is.True);
            Assert.That(MosaicWidth(obj), Is.EqualTo(20).Within(1e-9));
            Assert.That(obj.LastModified, Is.EqualTo(ServerModified), "a row taken whole is stamped as current");
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE));
        }

        /// <summary>
        /// A refresh that kept an edited field has not taken the whole row, so it must not stamp the cached copy as
        /// current: the updater skips a row whose LastModified matches the cached copy's. Once the edit is abandoned
        /// (Escape or a failed save puts the old shape back, <c>AnnotationToolActions.RestoreShape</c>), the same server
        /// row has to replace the kept shape.
        /// </summary>
        [Test]
        public async Task EditAbandonedAfterRefresh_SameServerRow_ReplacesTheKeptShape()
        {
            LocationObj obj = CachedLocation();
            obj.MosaicShape = UserSquare.ParseWKT();
            await _updater.Update(obj, ServerLocation());

            obj.MosaicShape = CachedSquare.ParseWKT();
            obj.DBAction = DBACTION.NONE;
            bool changed = await _updater.Update(obj, ServerLocation());

            Assert.That(changed, Is.True);
            Assert.That(MosaicWidth(obj), Is.EqualTo(20).Within(1e-9));
            Assert.That(VolumeWidth(obj), Is.EqualTo(20).Within(1e-9));
            Assert.That(obj.LastModified, Is.EqualTo(ServerModified));
        }

        [Test]
        public async Task PendingEdit_RefreshValuesAreNotRecordedAsEdits()
        {
            LocationObj obj = CachedLocation();
            obj.OffEdge = true;

            await _updater.Update(obj, ServerLocation());
            Location second = ServerLocation();
            second.Terminal = false;
            second.LastModified = Timestamp.FromDateTime(new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc));
            await _updater.Update(obj, second);

            Assert.That(obj.Terminal, Is.False, "a Terminal value the updater applied is not a local edit");
            Assert.That(obj.OffEdge, Is.True);
        }

        [Test]
        public async Task PendingDelete_Refresh_AppliesServerValuesAndStaysQueuedForDelete()
        {
            LocationObj obj = CachedLocation();
            obj.DBAction = DBACTION.DELETE;

            await _updater.Update(obj, ServerLocation());

            Assert.That(obj.Terminal, Is.True);
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.DELETE), "a refresh must not turn a queued delete into an update");
        }

        /// <summary>
        /// Every property a caller outside the model can set is either merged per field by the updater or is DBAction
        /// itself. A new public setter fails here until it records its edits and the updater decides how to merge it.
        /// </summary>
        [Test]
        public void EveryPublicSetter_IsAnEditableFieldTheUpdaterMerges()
        {
            string[] publicSetters = typeof(LocationObj)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.SetMethod?.IsPublic == true)
                .Select(p => p.Name)
                .OrderBy(n => n)
                .ToArray();

            Assert.That(publicSetters, Is.EquivalentTo(new[]
            {
                nameof(LocationObj.DBAction),
                nameof(LocationObj.MosaicShape),
                nameof(LocationObj.VolumeShape),
                nameof(LocationObj.TypeCode),
                nameof(LocationObj.Width),
                nameof(LocationObj.Terminal),
                nameof(LocationObj.OffEdge),
            }));
        }
    }
}
