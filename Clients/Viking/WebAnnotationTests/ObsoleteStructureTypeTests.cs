using System.Linq;
using AnnotationService.Types;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WebAnnotationModel;

namespace WebAnnotationTests
{
    /// <summary>
    /// Obsolete structure types (review q002050: types are never deleted, they are marked obsolete) are left out wherever a
    /// type is chosen for a new structure, and kept on the structures that already have them.
    /// </summary>
    [TestClass]
    public class ObsoleteStructureTypeTests
    {
        [TestMethod]
        public void ObsoleteTypesAreNotOfferedForNewStructures()
        {
            StructureTypeObj current = new(new StructureType { ID = 1, Name = "Cell", Code = "C" });
            StructureTypeObj obsolete = new(new StructureType { ID = 2, Name = "Old Cell", Code = "OC", Obsolete = true });

            Assert.IsTrue(obsolete.Obsolete);
            CollectionAssert.AreEqual(new[] { current }, StructureTypeObj.OfferedForNewStructures([current, obsolete, null]).ToArray());
        }
    }
}
