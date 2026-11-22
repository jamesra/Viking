using Grpc.Core;
using ProtoRectangle = Viking.gRPC.Geometry.V1.Rectangle;

namespace gRPCAnnotationService
{
    /// <summary>
    /// Bounds of the region a region query RPC was asked for.
    /// </summary>
    internal static class RegionBounds
    {
        /// <summary>The region's bounds; a missing region is an invalid argument.</summary>
        /// <exception cref="RpcException"><see cref="StatusCode.InvalidArgument"/> when <paramref name="region"/> is null.</exception>
        public static (double MinX, double MinY, double MaxX, double MaxY) BoundsOf(ProtoRectangle region)
        {
            if (region == null)
                throw new RpcException(new Status(StatusCode.InvalidArgument, "A region is required"));

            return (region.XMin, region.YMin, region.XMax, region.YMax);
        }
    }
}
