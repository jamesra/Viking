using System;
using System.Reflection;
using Google.Protobuf.WellKnownTypes;
using Geometry;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Viking.AnnotationServiceTypes.gRPC.V1;
using Viking.AnnotationServiceTypes.gRPC.V1.Protos;
using Viking.AnnotationServiceTypes.Interfaces;
using WebAnnotationModel.gRPC.Converters;
using WebAnnotationModel.Objects;
using WebAnnotationModel.ServerInterface;

namespace WebAnnotationModel.gRPC.Tests
{
    /// <summary>
    /// Pins <see cref="LocationServerToClientConverter"/>'s <see cref="ILocation"/> overload, the type
    /// <see cref="LocationStore"/> and <see cref="StructureStore"/> take it as: a proto <see cref="Location"/> converts
    /// exactly as through the concrete overload, and any other <see cref="ILocation"/> is refused.
    /// </summary>
    [TestFixture]
    public class LocationServerToClientConverterTests
    {
        private const string Square = "POLYGON ((0 0, 20 0, 20 20, 0 20, 0 0))";

        private static Location ServerLocation()
        {
            var loc = new Location
            {
                Id = 5,
                ParentId = 2,
                Section = 7,
                MosaicGeometry = Square.ParseWKT().ToShape(LocationType.POLYGON, Viking.gRPC.Geometry.V1.CoordinateSpace.Mosaic, null),
                VolumeGeometry = Square.ParseWKT().ToShape(LocationType.POLYGON, Viking.gRPC.Geometry.V1.CoordinateSpace.Volume, null),
                Terminal = true,
                OffEdge = true,
                Username = "server user",
                LastModified = Timestamp.FromDateTime(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc)),
            };
            loc.Links.Add(77);
            return loc;
        }

        [Test]
        public void StoreConverter_ConvertsAProtoLocationThroughTheStoresInterfaceType()
        {
            var services = new ServiceCollection();
            services.AddStandardLocationConverters();
            var converter = services.BuildServiceProvider().GetService<IObjectConverter<ILocation, LocationObj>>();
            Assert.That(converter, Is.Not.Null);

            LocationObj expected = new LocationServerToClientConverter().Convert(ServerLocation());
            LocationObj obj = converter.Convert(ServerLocation());

            Assert.That(obj.ID, Is.EqualTo(expected.ID));
            Assert.That(obj.ParentID, Is.EqualTo(expected.ParentID));
            Assert.That(obj.Section, Is.EqualTo(7));
            Assert.That(obj.TypeCode, Is.EqualTo(LocationType.POLYGON));
            Assert.That(obj.MosaicShape.BoundingBox.Width, Is.EqualTo(20).Within(1e-9));
            Assert.That(obj.VolumeShape.BoundingBox.Width, Is.EqualTo(20).Within(1e-9));
            Assert.That(obj.Terminal, Is.True);
            Assert.That(obj.OffEdge, Is.True);
            Assert.That(obj.Username, Is.EqualTo("server user"));
            Assert.That(obj.LastModified, Is.EqualTo(expected.LastModified));
            Assert.That(obj.Links, Does.Contain(77L));
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE));
        }

        /// <summary>
        /// The proto <see cref="Location"/> is the only <see cref="ILocation"/> the gRPC client receives; any other
        /// implementation is a programming error and is refused, as <see cref="LocationServerToClientUpdater"/> does.
        /// </summary>
        [Test]
        public void Converter_RefusesAnILocationThatIsNotAProtoLocation()
        {
            ILocation other = DispatchProxy.Create<ILocation, ServerRefreshDoesNotDirtyTests.UnimplementedProxy>();
            IObjectConverter<ILocation, LocationObj> converter = new LocationServerToClientConverter();

            var ex = Assert.Throws<ArgumentException>(() => converter.Convert(other));
            Assert.That(ex.ParamName, Is.EqualTo("src"));
            Assert.That(ex.Message, Does.Contain(other.GetType().FullName));

            var nullEx = Assert.Throws<ArgumentException>(() => converter.Convert(null));
            Assert.That(nullEx.ParamName, Is.EqualTo("src"));
            Assert.That(nullEx.Message, Does.Contain("got null"));
        }
    }
}
