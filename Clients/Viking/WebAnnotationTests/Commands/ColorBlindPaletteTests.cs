using Microsoft.VisualStudio.TestTools.UnitTesting;
using WebAnnotationModel;

namespace WebAnnotationTests.Commands
{
    /// <summary>
    /// The opt-in colour-blind palette (James pre-approved colour-blind modes, 2026-12-05): an ID maps stably to one of the
    /// seven Okabe-Ito colours, the hashed colour is unchanged while it is off, and switching recolours cached structures.
    /// </summary>
    [TestClass]
    public class ColorBlindPaletteTests
    {
        [TestCleanup]
        public void Cleanup() => StructureObj.ColorBlindPalette = false;

        [TestMethod]
        public void OffKeepsTheHashedColour()
        {
            StructureObj.ColorBlindPalette = false;
            Assert.AreEqual((uint)StructureObj.StableStringHash("42") | 0xFF0707FF, StructureObj.ColorForId(42));
        }

        [TestMethod]
        public void OnMapsEveryIdStablyToAnOkabeItoColour()
        {
            StructureObj.ColorBlindPalette = true;
            System.Collections.Generic.HashSet<uint> seen = [];
            for (long id = 1; id <= 500; id++)
            {
                uint colour = StructureObj.ColorForId(id);
                Assert.AreEqual(colour, StructureObj.ColorForId(id), "stable for one ID");
                CollectionAssert.Contains(new System.Collections.Generic.List<uint>(StructureObj.OkabeItoColors), colour);
                seen.Add(colour);
            }

            Assert.AreEqual(7, seen.Count, "all seven colours are used");
            CollectionAssert.DoesNotContain(new System.Collections.Generic.List<uint>(StructureObj.OkabeItoColors), 0xFF000000u, "no black on TEM");
        }

        [TestMethod]
        public void SwitchingRecoloursACachedStructure()
        {
            StructureObj.ColorBlindPalette = false;
            StructureObj structure = new(new AnnotationService.Types.Structure { ID = 180, TypeID = 1 });
            uint hashed = structure.Color;

            StructureObj.ColorBlindPalette = true;
            Assert.AreEqual(StructureObj.ColorForId(180), structure.Color);
            CollectionAssert.Contains(new System.Collections.Generic.List<uint>(StructureObj.OkabeItoColors), structure.Color);

            StructureObj.ColorBlindPalette = false;
            Assert.AreEqual(hashed, structure.Color);
        }

        [TestMethod]
        public void SwitchingAlsoReplacesAReRolledColour()
        {
            StructureObj structure = new(new AnnotationService.Types.Structure { ID = 181, TypeID = 1 });
            structure.Color = 0xFF123456;
            StructureObj.ColorBlindPalette = true;
            Assert.AreEqual(StructureObj.ColorForId(181), structure.Color);
        }
    }
}
