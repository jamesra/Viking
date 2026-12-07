using System;
using System.Globalization;
using System.Runtime.Serialization;

namespace Geometry.Transforms
{
    /// <summary>
    /// A linear map about a fixed centre followed by a translation, in double precision:
    /// <c>T(p) = A (p - center) + center + offset</c>, with A a 2x2 matrix acting on (X, Y) column vectors.
    /// Reads the two .stos types Nornir writes for rigid registrations that Rigid2D cannot hold (q000969, 2026-12-07):
    /// <list type="bullet">
    /// <item><c>CenteredSimilarity2DTransform_double_2_2 vp 6 scale angle cx cy tx ty</c>: A = scale x R(-angle) (Nornir negates
    /// the stored angle, so with the sign flipped it is Viking's <see cref="RigidTransform"/> plus a scale).</item>
    /// <item><c>FixedCenterOfRotationAffineTransform_double_2_2 vp 8 v0 v1 v2 v3 tx ty . . fp 2 cx cy</c>, as Nornir reads it
    /// (factory.ParseFixedCenterOfRotationAffineTransform, AffineMatrixTransform): X' = v2 dX + v0 dY, Y' = v3 dX + v1 dY. Nornir
    /// writes this type for a flipped (mirrored) rigid registration.</item>
    /// </list>
    /// The inverse is the exact 2x2 inverse; a singular matrix is refused when parsing.
    /// </summary>
    [Serializable]
    class CenteredAffineTransform : IITKSerialization, ITransformBasicInfo, ISerializable, IContinuousTransform, Geometry.ITransformInfo
    {
        public TransformBasicInfo Info { get; set; }

        /// <summary>Row-major A: X' = A00 dX + A01 dY, Y' = A10 dX + A11 dY.</summary>
        public readonly double A00, A01, A10, A11;

        private readonly double I00, I01, I10, I11;

        public readonly Vector2 Center;

        public Vector2 Offset { get; set; }

        public CenteredAffineTransform(double a00, double a01, double a10, double a11, Vector2 center, Vector2 offset, TransformBasicInfo info)
        {
            double det = (a00 * a11) - (a01 * a10);
            if (det == 0 || double.IsNaN(det) || double.IsInfinity(det))
                throw new ArgumentException($"The transform's matrix [[{a00}, {a01}], [{a10}, {a11}]] cannot be inverted");

            A00 = a00; A01 = a01; A10 = a10; A11 = a11;
            I00 = a11 / det; I01 = -a01 / det; I10 = -a10 / det; I11 = a00 / det;
            Center = center;
            Offset = offset;
            Info = info;
        }

        /// <summary><c>CenteredSimilarity2DTransform_double_2_2 vp 6 scale angle cx cy tx ty</c>, as Nornir reads it.</summary>
        public static CenteredAffineTransform FromCenteredSimilarity(double scale, double storedAngle, Vector2 center, Vector2 offset, TransformBasicInfo info)
        {
            double angle = -storedAngle;
            double c = Math.Cos(angle) * scale;
            double s = Math.Sin(angle) * scale;
            return new CenteredAffineTransform(c, -s, s, c, center, offset, info);
        }

        /// <summary><c>FixedCenterOfRotationAffineTransform_double_2_2 vp 8 v0 v1 v2 v3 tx ty . . fp 2 cx cy</c>, as Nornir reads it.</summary>
        public static CenteredAffineTransform FromFixedCenterOfRotationAffine(double[] vp, Vector2 center, TransformBasicInfo info) =>
            new(vp[2], vp[0], vp[3], vp[1], center, new Vector2(vp[4], vp[5]), info);

        /// <summary>Written as FixedCenterOfRotationAffine in Nornir's layout, which <see cref="FromFixedCenterOfRotationAffine"/> reads back.</summary>
        public string GetITKTransform() => string.Format(CultureInfo.InvariantCulture,
            "FixedCenterOfRotationAffineTransform_double_2_2 vp 8 {0:R} {1:R} {2:R} {3:R} {4:R} {5:R} 0 0 fp 2 {6:R} {7:R}",
            A01, A11, A00, A10, Offset.X, Offset.Y, Center.X, Center.Y);

        public override string ToString() => $"Centered affine [[{A00}, {A01}], [{A10}, {A11}]] about {Center}, offset {Offset}";

        public DateTime LastModified { get; }
        public void GetObjectData(SerializationInfo info, StreamingContext context) => throw new NotImplementedException();

        public Vector2 Transform(in Vector2 Point)
        {
            double dx = Point.X - Center.X;
            double dy = Point.Y - Center.Y;
            return new Vector2((A00 * dx) + (A01 * dy) + Center.X + Offset.X, (A10 * dx) + (A11 * dy) + Center.Y + Offset.Y);
        }

        public Vector2[] Transform(in Vector2[] Points)
        {
            Vector2[] output = new Vector2[Points.Length];
            for (int i = 0; i < Points.Length; i++)
                output[i] = Transform(Points[i]);
            return output;
        }

        public Vector2 InverseTransform(in Vector2 Point)
        {
            double dx = Point.X - Center.X - Offset.X;
            double dy = Point.Y - Center.Y - Offset.Y;
            return new Vector2((I00 * dx) + (I01 * dy) + Center.X, (I10 * dx) + (I11 * dy) + Center.Y);
        }

        public Vector2[] InverseTransform(in Vector2[] Points)
        {
            Vector2[] output = new Vector2[Points.Length];
            for (int i = 0; i < Points.Length; i++)
                output[i] = InverseTransform(Points[i]);
            return output;
        }

        public bool CanTransform(in Vector2 Point) => true;

        public bool TryTransform(in Vector2 Point, out Vector2 v)
        {
            v = Transform(Point);
            return true;
        }

        public bool[] TryTransform(in Vector2[] Points, out Vector2[] v)
        {
            v = Transform(Points);
            bool[] output = new bool[Points.Length];
            for (int i = 0; i < Points.Length; i++)
                output[i] = true;
            return output;
        }

        public bool CanInverseTransform(in Vector2 Point) => true;

        public bool TryInverseTransform(in Vector2 Point, out Vector2 v)
        {
            v = InverseTransform(Point);
            return true;
        }

        public bool[] TryInverseTransform(in Vector2[] Points, out Vector2[] v)
        {
            v = InverseTransform(Points);
            bool[] output = new bool[Points.Length];
            for (int i = 0; i < Points.Length; i++)
                output[i] = true;
            return output;
        }

        public void Translate(in Vector2 vector) => Offset += vector;
    }
}
