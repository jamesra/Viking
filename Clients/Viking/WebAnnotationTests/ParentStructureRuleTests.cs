using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WebAnnotation.UI;

namespace WebAnnotationTests
{
    /// <summary>
    /// <see cref="ParentStructureRule"/> (review q000901): a parent's type must be the child type's parent type or one of its
    /// ancestors, a type with no parent type takes any parent, and a structure never goes under itself or its descendants.
    /// The type table is RC1's (2026-12-06), where Ribbon cluster's parent type is Ribbon Synapse yet every one sits under a Cell.
    /// </summary>
    [TestClass]
    public class ParentStructureRuleTests
    {
        private const long Cell = 1, Conventional = 34, RibbonSynapse = 73, RibbonCluster = 227, GlialAdjacency = 267, Marker = 234;

        private static readonly Dictionary<long, (long? ParentID, string Name)> Types = new()
        {
            [Cell] = (null, "Cell"),
            [Conventional] = (Cell, "Conventional"),
            [RibbonSynapse] = (Cell, "Ribbon Synapse"),
            [RibbonCluster] = (RibbonSynapse, "Ribbon cluster"),
            [GlialAdjacency] = (Cell, "Glial Adjacency"),
            [Marker] = (null, "Marker"),
        };

        // Structure 10 is a cell; 11 its conventional synapse; 12 a ribbon synapse under 10.
        private static readonly Dictionary<long, long?> Parents = new() { [10] = null, [11] = 10, [12] = 10 };

        private static string? Refusal(long child, long childType, long candidate, long candidateType) =>
            ParentStructureRule.Refusal(child, childType, candidate, candidateType,
                t => Types.TryGetValue(t, out var v) ? v : null,
                s => Parents.TryGetValue(s, out long? p) ? p : null);

        [TestMethod]
        public void TheTypesParentTypeIsAccepted() =>
            Assert.IsNull(Refusal(99, GlialAdjacency, 10, Cell));

        [TestMethod]
        public void AnAncestorOfTheParentTypeIsAccepted()
        {
            Assert.IsNull(Refusal(99, RibbonCluster, 12, RibbonSynapse));
            Assert.IsNull(Refusal(99, RibbonCluster, 10, Cell), "RC1 puts every ribbon cluster under a cell");
        }

        [TestMethod]
        public void AWrongTypeIsRefusedWithBothNames()
        {
            string? why = Refusal(99, GlialAdjacency, 11, Conventional);
            Assert.IsNotNull(why);
            StringAssert.Contains(why, "Glial Adjacency goes under a Cell, not a Conventional");
        }

        [TestMethod]
        public void ATypeWithNoParentTypeTakesAnyParent() =>
            Assert.IsNull(Refusal(99, Marker, 11, Conventional));

        [TestMethod]
        public void AStructureIsNeverUnderItselfOrItsChild()
        {
            StringAssert.Contains(Refusal(10, Marker, 10, Cell), "its own parent");
            StringAssert.Contains(Refusal(10, Marker, 11, Conventional), "its own child");
        }
    }
}
