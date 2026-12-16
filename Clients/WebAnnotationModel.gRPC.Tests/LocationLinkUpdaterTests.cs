using System;
using System.Linq;
using Geometry;
using Viking.AnnotationServiceTypes.Interfaces;
using System.Threading.Tasks;
using Grpc.Net.Client;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Viking.AnnotationServiceTypes;
using WebAnnotationModel.Objects;

namespace WebAnnotationModel.gRPC.Tests
{
    /// <summary>
    /// Links added to or removed from the location link store reach <see cref="LocationObj.Links"/> through the
    /// <see cref="LocationLinkToLocationUpdater"/> that <c>ConfigureAnnotationModel</c> wires into
    /// <see cref="AnnotationStores"/>. No server: locations are added to the local cache without a parent (so no
    /// structure fetch), links go straight into the link cache, and channels are created lazily.
    /// </summary>
    [TestFixture]
    public class LocationLinkUpdaterTests
    {
        private const int WaitMs = 2000;

        private static ServiceProvider BuildProvider()
        {
            var services = new ServiceCollection();
            services.ConfigureAnnotationModel(
                opts => opts.Endpoint = new Uri("http://localhost:1"),
                (GrpcChannelOptions _) => { });
            return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = false });
        }

        private const string Square10 = "POLYGON ((0 0, 10 0, 10 10, 0 10, 0 0))";

        /// <summary>A parentless cached location with a shape (the region index needs a bounding box).</summary>
        private static LocationObj Square(long id)
        {
            var obj = new LocationObj(id)
            {
                TypeCode = LocationType.POLYGON,
                MosaicShape = Square10.ParseWKT(),
                VolumeShape = Square10.ParseWKT(),
            };
            obj.DBAction = DBACTION.NONE;
            return obj;
        }

        [Test]
        public async Task AddedAndRemovedLocationLink_ReachesBothCachedLocations()
        {
            using var sp = BuildProvider();
            var stores = sp.GetRequiredService<IAnnotationStores>();
            var a = await stores.Locations.Add(Square(5001));
            var b = await stores.Locations.Add(Square(5002));

            var link = await stores.LocationLinks.Add(new LocationLinkObj(5001, 5002));

            Assert.That(() => a.LinksCopy, Is.EqualTo(new long[] { 5002 }).After(WaitMs, 10));
            Assert.That(() => b.LinksCopy, Is.EqualTo(new long[] { 5001 }).After(WaitMs, 10));

            await stores.LocationLinks.Remove(link.ID);

            Assert.That(() => a.LinksCopy.Length + b.LinksCopy.Length, Is.Zero.After(WaitMs, 10));
        }

        [Test]
        public async Task LinkWithOneEndUncached_UpdatesOnlyTheCachedLocation()
        {
            using var sp = BuildProvider();
            var stores = sp.GetRequiredService<IAnnotationStores>();
            var cached = await stores.Locations.Add(Square(6001));
            var unrelated = await stores.Locations.Add(Square(6003));

            var toUncachedHigh = await stores.LocationLinks.Add(new LocationLinkObj(6001, 6002));
            var toUncachedLow = await stores.LocationLinks.Add(new LocationLinkObj(6000, 6001));

            Assert.That(() => cached.LinksCopy.OrderBy(x => x).ToArray(),
                Is.EqualTo(new long[] { 6000, 6002 }).After(WaitMs, 10));
            Assert.That(unrelated.LinksCopy, Is.Empty);

            await stores.LocationLinks.Remove(toUncachedHigh.ID);

            Assert.That(() => cached.LinksCopy, Is.EqualTo(new long[] { 6000 }).After(WaitMs, 10));

            await stores.LocationLinks.Remove(toUncachedLow.ID);

            Assert.That(() => cached.LinksCopy, Is.Empty.After(WaitMs, 10));
        }

        [Test]
        public async Task LinkRemovedAndAddedAgain_ReachesBothLocationsAgain()
        {
            using var sp = BuildProvider();
            var stores = sp.GetRequiredService<IAnnotationStores>();
            var a = await stores.Locations.Add(Square(7001));
            var b = await stores.Locations.Add(Square(7002));

            var link = await stores.LocationLinks.Add(new LocationLinkObj(7002, 7001));
            Assert.That(() => a.LinksCopy.Length + b.LinksCopy.Length, Is.EqualTo(2).After(WaitMs, 10));

            await stores.LocationLinks.Remove(link.ID);
            Assert.That(() => a.LinksCopy.Length + b.LinksCopy.Length, Is.Zero.After(WaitMs, 10));

            await stores.LocationLinks.Add(new LocationLinkObj(7001, 7002));

            Assert.That(() => a.LinksCopy, Is.EqualTo(new long[] { 7002 }).After(WaitMs, 10));
            Assert.That(() => b.LinksCopy, Is.EqualTo(new long[] { 7001 }).After(WaitMs, 10));
        }
    }
}
