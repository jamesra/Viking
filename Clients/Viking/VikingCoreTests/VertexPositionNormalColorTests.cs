using FsCheck;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using VikingXNAGraphics;

namespace VikingCoreTests
{
    /// <summary>
    /// Pins the Equals/GetHashCode contract for <see cref="VertexPositionNormalColor"/>
    /// and guards against the original bug where GetHashCode used Position twice
    /// instead of including Normal.
    /// </summary>
    [TestClass]
    public class VertexPositionNormalColorTests
    {
        private static readonly Vector3 Pos1 = new(1, 2, 3);
        private static readonly Vector3 Pos2 = new(4, 5, 6);
        private static readonly Vector3 Norm1 = new(0, 0, 1);
        private static readonly Vector3 Norm2 = new(0, 1, 0);
        private static readonly Color Col1 = Color.Red;
        private static readonly Color Col2 = Color.Blue;

        [TestMethod]
        public void Equals_SameFields_ReturnsTrue()
        {
            var a = new VertexPositionNormalColor(Pos1, Norm1, Col1);
            var b = new VertexPositionNormalColor(Pos1, Norm1, Col1);
            Assert.IsTrue(a.Equals(b));
            Assert.IsTrue(a == b);
        }

        [TestMethod]
        public void Equals_DifferentNormal_ReturnsFalse()
        {
            var a = new VertexPositionNormalColor(Pos1, Norm1, Col1);
            var b = new VertexPositionNormalColor(Pos1, Norm2, Col1);
            Assert.IsFalse(a.Equals(b));
            Assert.IsTrue(a != b);
        }

        [TestMethod]
        public void Equals_DifferentPosition_ReturnsFalse()
        {
            var a = new VertexPositionNormalColor(Pos1, Norm1, Col1);
            var b = new VertexPositionNormalColor(Pos2, Norm1, Col1);
            Assert.IsFalse(a.Equals(b));
        }

        [TestMethod]
        public void Equals_DifferentColor_ReturnsFalse()
        {
            var a = new VertexPositionNormalColor(Pos1, Norm1, Col1);
            var b = new VertexPositionNormalColor(Pos1, Norm1, Col2);
            Assert.IsFalse(a.Equals(b));
        }

        [TestMethod]
        public void GetHashCode_EqualVertices_SameHash()
        {
            var a = new VertexPositionNormalColor(Pos1, Norm1, Col1);
            var b = new VertexPositionNormalColor(Pos1, Norm1, Col1);
            Assert.AreEqual(a.GetHashCode(), b.GetHashCode());
        }

        [TestMethod]
        [Description("Regression: original bug used Position twice, ignoring Normal")]
        public void GetHashCode_DifferentNormal_DifferentHash()
        {
            var a = new VertexPositionNormalColor(Pos1, Norm1, Col1);
            var b = new VertexPositionNormalColor(Pos1, Norm2, Col1);
            Assert.AreNotEqual(a.GetHashCode(), b.GetHashCode(),
                "GetHashCode must include Normal; vertices with different normals should not collide.");
        }

        [TestMethod]
        public void GetHashCode_DifferentPosition_DifferentHash()
        {
            var a = new VertexPositionNormalColor(Pos1, Norm1, Col1);
            var b = new VertexPositionNormalColor(Pos2, Norm1, Col1);
            Assert.AreNotEqual(a.GetHashCode(), b.GetHashCode());
        }

        [TestMethod]
        public void GetHashCode_DifferentColor_DifferentHash()
        {
            var a = new VertexPositionNormalColor(Pos1, Norm1, Col1);
            var b = new VertexPositionNormalColor(Pos1, Norm1, Col2);
            Assert.AreNotEqual(a.GetHashCode(), b.GetHashCode());
        }

        [TestMethod]
        [Description("Mutation guard: mutating Normal changes hash")]
        public void GetHashCode_MutatingNormal_ChangesHash()
        {
            var v = new VertexPositionNormalColor(Pos1, Norm1, Col1);
            int before = v.GetHashCode();
            v.Normal = Norm2;
            Assert.AreNotEqual(before, v.GetHashCode(),
                "Mutating Normal must change GetHashCode.");
        }

        [TestMethod]
        [Description("Mutation guard: mutating Color changes hash")]
        public void GetHashCode_MutatingColor_ChangesHash()
        {
            var v = new VertexPositionNormalColor(Pos1, Norm1, Col1);
            int before = v.GetHashCode();
            v.Color = Col2;
            Assert.AreNotEqual(before, v.GetHashCode(),
                "Mutating Color must change GetHashCode.");
        }

        [TestMethod]
        public void OperatorEquals_BoxedEquals_Consistent()
        {
            var a = new VertexPositionNormalColor(Pos1, Norm1, Col1);
            var b = new VertexPositionNormalColor(Pos1, Norm1, Col1);
            Assert.IsTrue(a.Equals((object)b));
        }

        [TestMethod]
        public void Equals_Object_WrongType_ReturnsFalse()
        {
            var a = new VertexPositionNormalColor(Pos1, Norm1, Col1);
            Assert.IsFalse(a.Equals("not a vertex"));
        }

        /// <summary>
        /// Coordinates at the sizes vertices hold: unit-normal components, volume positions out to ±500,000 in
        /// steps of 1/8, and both zeros (equal under ==, so they must hash alike).
        /// </summary>
        private static readonly Gen<float> Coordinates = Gen.OneOf(
            Gen.Choose(-1000, 1000).Select(i => i / 1000f),
            Gen.Choose(-4000000, 4000000).Select(i => i / 8f),
            Gen.Elements(0f, -0f));

        private static readonly Gen<Vector3> Vectors =
            from x in Coordinates
            from y in Coordinates
            from z in Coordinates
            select new Vector3(x, y, z);

        private static readonly Gen<Color> Colors =
            from r in Gen.Choose(0, 255)
            from g in Gen.Choose(0, 255)
            from b in Gen.Choose(0, 255)
            from a in Gen.Choose(0, 255)
            select new Color(r, g, b, a);

        private static readonly Gen<VertexPositionNormalColor> Vertices =
            from position in Vectors
            from normal in Vectors
            from color in Colors
            select new VertexPositionNormalColor(position, normal, color);

        /// <summary>
        /// A vertex and a second one that shares a random subset of its fields, so pairs range from equal (all
        /// three shared, one case in eight) through one field apart to unrelated.
        /// </summary>
        private static readonly Arbitrary<(VertexPositionNormalColor A, VertexPositionNormalColor B)> RelatedPairs =
            (from a in Vertices
             from other in Vertices
             from shared in Gen.Choose(0, 7)
             select (a, new VertexPositionNormalColor(
                 (shared & 1) != 0 ? a.Position : other.Position,
                 (shared & 2) != 0 ? a.Normal : other.Normal,
                 (shared & 4) != 0 ? a.Color : other.Color))).ToArbitrary();

        /// <summary>
        /// A vertex and a copy with the smallest possible change to one field: one coordinate of the position or
        /// normal moved to the neighbouring float, or one colour channel moved one level.
        /// </summary>
        private static readonly Arbitrary<(VertexPositionNormalColor Original, VertexPositionNormalColor Nudged)> OneFieldNudged =
            (from v in Vertices
             from field in Gen.Choose(0, 2)
             from component in Gen.Choose(0, 2)
             select (v, field switch
             {
                 0 => new VertexPositionNormalColor(Nudge(v.Position, component), v.Normal, v.Color),
                 1 => new VertexPositionNormalColor(v.Position, Nudge(v.Normal, component), v.Color),
                 _ => new VertexPositionNormalColor(v.Position, v.Normal, Nudge(v.Color, component)),
             })).ToArbitrary();

        /// <summary>
        /// The float whose bit pattern is one greater: the neighbouring representable value, one step further
        /// from zero. Valid for the finite values the generators and examples use.
        /// </summary>
        private static float AdjacentFloat(float value) =>
            BitConverter.ToSingle(BitConverter.GetBytes(BitConverter.ToInt32(BitConverter.GetBytes(value), 0) + 1), 0);

        private static Vector3 Nudge(Vector3 v, int component) => component switch
        {
            0 => new Vector3(AdjacentFloat(v.X), v.Y, v.Z),
            1 => new Vector3(v.X, AdjacentFloat(v.Y), v.Z),
            _ => new Vector3(v.X, v.Y, AdjacentFloat(v.Z)),
        };

        private static Color Nudge(Color c, int channel) => channel switch
        {
            0 => new Color((c.R + 1) % 256, c.G, c.B, c.A),
            1 => new Color(c.R, (c.G + 1) % 256, c.B, c.A),
            _ => new Color(c.R, c.G, (c.B + 1) % 256, c.A),
        };

        [TestMethod]
        public void EqualsAndGetHashCode_AgreeOnGeneratedPairs()
        {
            Prop.ForAll(RelatedPairs, pair =>
            {
                var (a, b) = pair;
                bool fieldsEqual = a.Position == b.Position && a.Normal == b.Normal && a.Color == b.Color;
                bool eq = a.Equals(b);
                return eq == fieldsEqual
                    && eq == b.Equals(a)
                    && eq == (a == b)
                    && eq == !(a != b)
                    && eq == a.Equals((object)b)
                    && (!eq || a.GetHashCode() == b.GetHashCode());
            }).QuickCheckThrowOnFailure();
        }

        /// <summary>
        /// Exact for the odd-multiplier combine in GetHashCode: multiplying by an odd number loses nothing, so a
        /// field whose own hash changed cannot be cancelled or rounded away. A combine that divides, or drops a
        /// field, fails here on nudges of the last coordinate, which move that field's hash by only a few counts.
        /// </summary>
        [TestMethod]
        public void GetHashCode_ChangesWhenOneFieldHashChanges()
        {
            Prop.ForAll(OneFieldNudged, pair =>
            {
                var (original, nudged) = pair;
                bool fieldHashChanged = original.Position.GetHashCode() != nudged.Position.GetHashCode()
                    || original.Normal.GetHashCode() != nudged.Normal.GetHashCode()
                    || original.Color.GetHashCode() != nudged.Color.GetHashCode();
                return !original.Equals(nudged)
                    && (!fieldHashChanged || original.GetHashCode() != nudged.GetHashCode());
            }).QuickCheckThrowOnFailure();
        }

        [TestMethod]
        [Description("Named example of GetHashCode_ChangesWhenOneFieldHashChanges: kills hash / 397 on the Normal line")]
        public void GetHashCode_PositionOneFloatStepApart_DifferentHash()
        {
            var a = new VertexPositionNormalColor(Pos1, Norm1, Col1);
            var b = new VertexPositionNormalColor(new Vector3(Pos1.X, Pos1.Y, AdjacentFloat(Pos1.Z)), Norm1, Col1);
            Assert.AreNotEqual(a.Position, b.Position);
            Assert.AreNotEqual(a.GetHashCode(), b.GetHashCode());
        }

        [TestMethod]
        [Description("Named example of GetHashCode_ChangesWhenOneFieldHashChanges: kills hash / 397 on the Color line")]
        public void GetHashCode_NormalOneFloatStepApart_DifferentHash()
        {
            var a = new VertexPositionNormalColor(Pos1, Norm1, Col1);
            var b = new VertexPositionNormalColor(Pos1, new Vector3(Norm1.X, Norm1.Y, AdjacentFloat(Norm1.Z)), Col1);
            Assert.AreNotEqual(a.Normal, b.Normal);
            Assert.AreNotEqual(a.GetHashCode(), b.GetHashCode());
        }

        [TestMethod]
        [Description("A mirrored coordinate changes only the top bit of that field's hash, which an even multiplier shifts out")]
        public void GetHashCode_LastCoordinateMirrored_DifferentHash()
        {
            var a = new VertexPositionNormalColor(Pos1, Norm1, Col1);
            var mirroredPosition = new VertexPositionNormalColor(new Vector3(Pos1.X, Pos1.Y, -Pos1.Z), Norm1, Col1);
            var flippedNormal = new VertexPositionNormalColor(Pos1, new Vector3(Norm1.X, Norm1.Y, -Norm1.Z), Col1);
            Assert.AreNotEqual(a.GetHashCode(), mirroredPosition.GetHashCode(), "position mirrored in Z");
            Assert.AreNotEqual(a.GetHashCode(), flippedNormal.GetHashCode(), "normal flipped");
        }

        [TestMethod]
        [Description("An order-blind combine (a plain sum, as the original bug was) hashes these alike")]
        public void GetHashCode_PositionAndNormalSwapped_DifferentHash()
        {
            var a = new VertexPositionNormalColor(Pos1, Norm1, Col1);
            var b = new VertexPositionNormalColor(Norm1, Pos1, Col1);
            Assert.AreNotEqual(a.GetHashCode(), b.GetHashCode());
        }

        [TestMethod]
        public void GetHashCode_PositiveAndNegativeZero_EqualVerticesSameHash()
        {
            const float negativeZero = -0f;
            Assert.IsTrue(float.IsNegativeInfinity(1f / negativeZero), "the literal must be negative zero for this test to mean anything");

            var a = new VertexPositionNormalColor(new Vector3(0f, 2, 3), new Vector3(0, 0f, 1), Col1);
            var b = new VertexPositionNormalColor(new Vector3(negativeZero, 2, 3), new Vector3(0, negativeZero, 1), Col1);
            Assert.IsTrue(a.Equals(b));
            Assert.AreEqual(a.GetHashCode(), b.GetHashCode());
        }
    }
}
