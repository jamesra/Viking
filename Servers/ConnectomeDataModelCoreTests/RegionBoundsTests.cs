using FsCheck;
using Grpc.Core;
using gRPCAnnotationService;
using Xunit;
using ProtoRectangle = Viking.gRPC.Geometry.V1.Rectangle;

namespace ConnectomeDataModelCoreTests
{
    /// <summary>
    /// Pins <see cref="RegionBounds.BoundsOf"/>, the region check shared by the location and structure
    /// region queries: a missing region is <see cref="StatusCode.InvalidArgument"/>, and a present one
    /// comes back field for field, unnormalized, so the SQL range predicates see exactly what the client sent.
    /// </summary>
    public class RegionBoundsTests
    {
        [Fact]
        public void MissingRegionIsAnInvalidArgument()
        {
            var ex = Assert.Throws<RpcException>(() => RegionBounds.BoundsOf(null));
            Assert.Equal(StatusCode.InvalidArgument, ex.StatusCode);
            Assert.Equal("A region is required", ex.Status.Detail);
        }

        /// <summary>A default rectangle is a real, empty region at the origin, not a missing one.</summary>
        [Fact]
        public void DefaultRegionIsTheOrigin()
        {
            Assert.Equal((0.0, 0.0, 0.0, 0.0), RegionBounds.BoundsOf(new ProtoRectangle()));
        }

        /// <summary>Each bound comes from its own field, across volume-scale magnitudes and inverted rectangles.</summary>
        [Fact]
        public void BoundsAreTheRegionFieldsUnchanged()
        {
            var coordinate = Arb.Default.NormalFloat().Generator.Select(f => f.Get * 1e6);
            var regions = from xMin in coordinate
                          from yMin in coordinate
                          from xMax in coordinate
                          from yMax in coordinate
                          select new ProtoRectangle { XMin = xMin, YMin = yMin, XMax = xMax, YMax = yMax };

            Prop.ForAll(Arb.From(regions), region =>
            {
                var bounds = RegionBounds.BoundsOf(region);
                return bounds.MinX == region.XMin && bounds.MinY == region.YMin
                    && bounds.MaxX == region.XMax && bounds.MaxY == region.YMax;
            }).QuickCheckThrowOnFailure();
        }

        [Fact]
        public void DistinctFieldsLandInTheirOwnBounds()
        {
            var bounds = RegionBounds.BoundsOf(new ProtoRectangle { XMin = 1, YMin = 2, XMax = 3, YMax = 4 });
            Assert.Equal((1.0, 2.0, 3.0, 4.0), bounds);
        }
    }
}
