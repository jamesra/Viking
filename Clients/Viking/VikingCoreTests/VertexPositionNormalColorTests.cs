using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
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
    }
}
