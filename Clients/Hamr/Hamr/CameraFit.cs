using Microsoft.Xna.Framework;
using System;

namespace Hamr
{
    /// <summary>
    /// Finds the tightest camera for a fixed viewing direction that shows every point it is given, in one streaming pass
    /// that keeps no list of the points.
    ///
    /// In the camera basis (x right, y up, z toward the camera) a point (u, v, w) is inside the view of a camera at
    /// (cu, cv, cw) when |u - cu| &lt;= tH (cw - w) and |v - cv| &lt;= tV (cw - w), with tH and tV the tangents of the half
    /// fields of view.  With A = max(u + tH w) and B = max(-u + tH w), the smallest cw that holds every point is
    /// (A + B) / (2 tH), reached at cu = (A - B) / 2; the vertical axis gives the same with tV.  The camera sits at the
    /// larger cw.
    /// </summary>
    internal sealed class CameraFit
    {
        readonly Vector3 _right, _up, _towardCamera;
        readonly double _tanHorizontal, _tanVertical;
        double _maxRight = double.NegativeInfinity, _maxLeft = double.NegativeInfinity;
        double _maxUp = double.NegativeInfinity, _maxDown = double.NegativeInfinity;
        double _minDepth = double.PositiveInfinity, _maxDepth = double.NegativeInfinity;

        /// <summary>
        /// A fit for a camera that sits on <paramref name="direction"/> from what it looks at, with z up on screen
        /// (y up when the direction is vertical): the same basis the scene camera builds from its position and target.
        /// </summary>
        /// <param name="direction">Unit vector from the target toward the camera.</param>
        /// <param name="verticalFieldOfView">Full vertical field of view, radians.</param>
        /// <param name="aspect">Viewport width over height.</param>
        public CameraFit(Vector3 direction, float verticalFieldOfView, float aspect)
        {
            _towardCamera = direction;
            Vector3 xaxis = Vector3.Cross(Vector3.UnitZ, direction);
            if (xaxis.LengthSquared() < 1e-6f)
                xaxis = Vector3.Cross(Vector3.UnitY, direction);
            _right = Vector3.Normalize(xaxis);
            _up = Vector3.Normalize(Vector3.Cross(direction, _right));
            _tanVertical = Math.Tan(verticalFieldOfView * 0.5);
            _tanHorizontal = _tanVertical * aspect;
        }

        /// <summary>Number of points added so far (points with a non-finite coordinate are skipped).</summary>
        public int Count { get; private set; }

        public void Add(Vector3 p)
        {
            if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z))
                return;

            double u = Vector3.Dot(p, _right), v = Vector3.Dot(p, _up), w = Vector3.Dot(p, _towardCamera);
            _maxRight = Math.Max(_maxRight, _tanHorizontal * w + u);
            _maxLeft = Math.Max(_maxLeft, _tanHorizontal * w - u);
            _maxUp = Math.Max(_maxUp, _tanVertical * w + v);
            _maxDown = Math.Max(_maxDown, _tanVertical * w - v);
            _minDepth = Math.Min(_minDepth, w);
            _maxDepth = Math.Max(_maxDepth, w);
            Count++;
        }

        /// <summary>Give <paramref name="add"/> the eight corners of a box.</summary>
        public static void ForEachCorner(Vector3 min, Vector3 max, Action<Vector3> add)
        {
            for (int corner = 0; corner < 8; corner++)
                add(new Vector3((corner & 1) == 0 ? min.X : max.X, (corner & 2) == 0 ? min.Y : max.Y, (corner & 4) == 0 ? min.Z : max.Z));
        }

        /// <summary>
        /// The camera that frames everything added.  The tight fit is backed off along the direction by
        /// <paramref name="margin"/>, as a factor on the distance from the camera to the depth of the points' centre.
        /// </summary>
        /// <param name="margin">Factor of at least 1 on that distance; 1 touches the view's edge.</param>
        /// <param name="minDistance">Floor for the distance, so one point or a flat cloud still has a view.</param>
        /// <param name="lookAt">The point on the view axis, at the depth of the centre.</param>
        /// <param name="distance">From the camera to <paramref name="lookAt"/>.</param>
        /// <param name="farDepth">Distance from the camera to the farthest point, for the far clip plane.</param>
        /// <returns>False when no point was added.</returns>
        public bool TrySolve(float margin, float minDistance, out Vector3 position, out Vector3 lookAt, out float distance,
            out float farDepth)
        {
            position = lookAt = Vector3.Zero;
            distance = farDepth = 0;
            if (Count == 0)
                return false;

            double cu = (_maxRight - _maxLeft) / 2, cv = (_maxUp - _maxDown) / 2;
            double cw = Math.Max((_maxRight + _maxLeft) / (2 * _tanHorizontal), (_maxUp + _maxDown) / (2 * _tanVertical));
            double centerDepth = (_minDepth + _maxDepth) / 2;

            double toCenter = Math.Max(cw - centerDepth, minDistance) * margin;
            Vector3 onAxis = _right * (float)cu + _up * (float)cv;
            lookAt = onAxis + _towardCamera * (float)centerDepth;
            position = lookAt + _towardCamera * (float)toCenter;
            distance = (float)toCenter;
            farDepth = (float)(toCenter + (centerDepth - _minDepth));
            return true;
        }
    }
}
