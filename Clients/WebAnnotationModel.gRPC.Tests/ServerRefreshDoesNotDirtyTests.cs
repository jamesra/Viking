using System;
using System.Reflection;
using System.Threading.Tasks;
using Google.Protobuf.WellKnownTypes;
using Geometry;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Viking.AnnotationServiceTypes.gRPC.V1.Protos;
using Viking.AnnotationServiceTypes.Interfaces;
using WebAnnotationModel.gRPC.Converters;
using WebAnnotationModel.Objects;
using Viking.AnnotationServiceTypes.gRPC.V1;

namespace WebAnnotationModel.gRPC.Tests
{
    /// <summary>
    /// Pins that a server refresh of a cached location or structure type is not a local edit: the object keeps
    /// DBAction NONE, so the next Save does not send the server's values back under the current user's name (the WCF
    /// store's InternalUpdate also left refreshed objects NONE). An object with an unsaved local edit keeps the fields
    /// the user edited until that edit is saved. Runs without a server: the updaters are called directly.
    /// </summary>
    [TestFixture]
    public class ServerRefreshDoesNotDirtyTests
    {
        private const string CachedSquare = "POLYGON ((0 0, 10 0, 10 10, 0 10, 0 0))";
        private const string ServerSquare = "POLYGON ((0 0, 20 0, 20 20, 0 20, 0 0))";

        private static LocationObj CachedLocation()
        {
            var obj = new LocationObj(5, 2)
            {
                TypeCode = LocationType.POLYGON,
                MosaicShape = CachedSquare.ParseWKT(),
                VolumeShape = CachedSquare.ParseWKT(),
                Terminal = false,
            };
            obj.DBAction = DBACTION.NONE;
            return obj;
        }

        private static Location ServerLocation() =>
            new Location
            {
                Id = 5,
                ParentId = 2,
                Section = 1,
                MosaicGeometry = ServerSquare.ParseWKT().ToShape(LocationType.POLYGON, Viking.gRPC.Geometry.V1.CoordinateSpace.Mosaic, null),
                VolumeGeometry = ServerSquare.ParseWKT().ToShape(LocationType.POLYGON, Viking.gRPC.Geometry.V1.CoordinateSpace.Volume, null),
                Terminal = true,
                Username = "other user",
                LastModified = Timestamp.FromDateTime(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc)),
            };

        [Test]
        public async Task LocationRefresh_AppliesServerValues_AndStaysNone()
        {
            LocationObj obj = CachedLocation();

            bool changed = await new LocationServerToClientUpdater().Update(obj, ServerLocation());

            Assert.That(changed, Is.True);
            Assert.That(obj.Terminal, Is.True);
            Assert.That(obj.Username, Is.EqualTo("other user"));
            Assert.That(obj.MosaicShape.BoundingBox.Width, Is.EqualTo(20).Within(1e-9));
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE), "a server refresh is not queued for Save");
        }

        /// <summary>
        /// A location built from a server payload mirrors the server (NONE), so it is not sent back on Save and the next
        /// refresh is applied rather than skipped as an unsaved edit.
        /// </summary>
        [Test]
        public async Task LocationFromServer_StartsNone_AndTakesLaterRefreshes()
        {
            Location first = ServerLocation();
            first.Terminal = false;
            first.LastModified = Timestamp.FromDateTime(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            LocationObj obj = new LocationServerToClientConverter().Convert(first);
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE));

            bool changed = await new LocationServerToClientUpdater().Update(obj, ServerLocation());

            Assert.That(changed, Is.True);
            Assert.That(obj.Terminal, Is.True);
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE));
        }

        /// <summary>
        /// A refresh carrying the cached LastModified is the same row: its shapes are not parsed again, but its links,
        /// which live in their own table, are synced.
        /// </summary>
        [Test]
        public async Task LocationRefresh_SameLastModified_SyncsLinksOnly()
        {
            LocationObj obj = new LocationServerToClientConverter().Convert(ServerLocation());
            Location same = ServerLocation();
            same.Terminal = false;
            same.Links.Add(77);

            bool changed = await new LocationServerToClientUpdater().Update(obj, same);

            Assert.That(changed, Is.False);
            Assert.That(obj.Terminal, Is.True, "the row was not re-applied");
            Assert.That(obj.Links, Does.Contain(77L));
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE));
        }

        [Test]
        public async Task LocationRefresh_WithUnsavedEdit_KeepsTheEdit()
        {
            LocationObj obj = CachedLocation();
            obj.OffEdge = true;
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.UPDATE));

            bool changed = await new LocationServerToClientUpdater().Update(obj, ServerLocation());

            Assert.That(changed, Is.True);
            Assert.That(obj.OffEdge, Is.True);
            Assert.That(obj.Terminal, Is.True, "a field the user did not edit takes the server's value");
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.UPDATE));
        }

        [Test]
        public async Task LocationEditAfterRefresh_IsStillQueued()
        {
            LocationObj obj = CachedLocation();
            await new LocationServerToClientUpdater().Update(obj, ServerLocation());

            obj.Terminal = false;

            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.UPDATE));
        }

        /// <summary>
        /// LocationStore takes its updater as <c>IObjectUpdater&lt;LocationObj, ILocation&gt;</c>; a proto location passed
        /// through that interface is applied exactly as through the concrete overload.
        /// </summary>
        [Test]
        public async Task LocationStoreUpdater_AppliesAProtoLocationThroughTheStoresInterfaceType()
        {
            var services = new ServiceCollection();
            services.AddStandardLocationConverters();
            var updater = services.BuildServiceProvider()
                .GetService<WebAnnotationModel.ServerInterface.IObjectUpdater<LocationObj, ILocation>>();
            Assert.That(updater, Is.Not.Null);

            LocationObj obj = CachedLocation();
            bool changed = await updater.Update(obj, ServerLocation());

            Assert.That(changed, Is.True);
            Assert.That(obj.Terminal, Is.True);
            Assert.That(obj.MosaicShape.BoundingBox.Width, Is.EqualTo(20).Within(1e-9));
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE));
        }

        /// <summary>
        /// The proto <see cref="Location"/> is the only <see cref="ILocation"/> the gRPC client receives; any other
        /// implementation is a programming error and is refused, as <see cref="StructureServerToClientUpdater"/> does.
        /// </summary>
        [Test]
        public void LocationUpdater_RefusesAnILocationThatIsNotAProtoLocation()
        {
            ILocation other = DispatchProxy.Create<ILocation, UnimplementedProxy>();
            WebAnnotationModel.ServerInterface.IObjectUpdater<LocationObj, ILocation> updater = new LocationServerToClientUpdater();
            LocationObj obj = CachedLocation();

            var ex = Assert.ThrowsAsync<ArgumentException>(() => updater.Update(obj, other));

            Assert.That(ex.ParamName, Is.EqualTo("update"));
            Assert.That(ex.Message, Does.Contain(other.GetType().FullName));
            Assert.That(obj.Terminal, Is.False, "the cached location is untouched");
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE));

            var nullEx = Assert.ThrowsAsync<ArgumentException>(() => updater.Update(obj, null));
            Assert.That(nullEx.Message, Does.Contain("got null"));
        }

        public class UnimplementedProxy : DispatchProxy
        {
            protected override object Invoke(MethodInfo targetMethod, object[] args) =>
                throw new NotSupportedException(targetMethod?.Name);
        }

        [Test]
        public async Task StructureTypeRefresh_AppliesServerValues_AndStaysNone()
        {
            var obj = new StructureTypeObj(3) { Name = "cached", Code = "C" };
            obj.DBAction = DBACTION.NONE;

            bool changed = await new StructureTypeServerToClientUpdater().Update(obj,
                new StructureType { Id = 3, Name = "server", Code = "S", Notes = string.Empty, Color = 0xFF00FF00u });

            Assert.That(changed, Is.True);
            Assert.That(obj.Name, Is.EqualTo("server"));
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE));
        }

        /// <summary>
        /// StructureTypeStore takes its updater as <c>IObjectUpdater&lt;StructureTypeObj, IStructureType&gt;</c>; without that
        /// registration a refreshed type kept its cached values.
        /// </summary>
        [Test]
        public async Task StructureTypeStoreUpdater_IsRegisteredForTheStoresInterfaceType()
        {
            var services = new ServiceCollection();
            services.AddStandardStructureTypeConverters();
            var updater = services.BuildServiceProvider()
                .GetService<WebAnnotationModel.ServerInterface.IObjectUpdater<StructureTypeObj, IStructureType>>();
            Assert.That(updater, Is.Not.Null);

            var obj = new StructureTypeObj(3) { Name = "cached", Code = "C" };
            obj.DBAction = DBACTION.NONE;
            await updater.Update(obj, new StructureType { Id = 3, Name = "server", Code = "S", Notes = string.Empty, Color = 0xFF00FF00u });

            Assert.That(obj.Name, Is.EqualTo("server"));
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE));
        }
    }
}
