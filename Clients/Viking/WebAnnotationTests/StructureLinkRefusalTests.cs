using Microsoft.VisualStudio.TestTools.UnitTesting;
using WebAnnotation.ViewModel;
using WebAnnotationModel;
using ServiceStructure = AnnotationService.Types.Structure;

namespace WebAnnotationTests
{
    /// <summary>
    /// <see cref="StructureLinkViewModelBase.StructureLinkRefusal"/> names why a structure link is refused (review q000900),
    /// and <see cref="StructureLinkViewModelBase.IsValidStructureLinkTarget(StructureObj, StructureObj)"/> agrees with it.
    /// Cases without parents or links, so no store lookup is needed (a link builds StructureLinkObj, which reaches the WCF stores).
    /// </summary>
    [TestClass]
    public class StructureLinkRefusalTests
    {
        private static StructureObj Make(long id) =>
            new(new ServiceStructure { ID = id });

        [TestMethod]
        public void AStructureAndItselfAreRefused()
        {
            StructureObj a = Make(1);
            StringAssert.Contains(StructureLinkViewModelBase.StructureLinkRefusal(a, a), "itself");
            Assert.IsFalse(StructureLinkViewModelBase.IsValidStructureLinkTarget(a, a));
        }

        [TestMethod]
        public void TwoUnlinkedTopLevelStructuresMayLink()
        {
            StructureObj a = Make(1);
            StructureObj b = Make(2);
            Assert.IsNull(StructureLinkViewModelBase.StructureLinkRefusal(b, a));
            Assert.IsTrue(StructureLinkViewModelBase.IsValidStructureLinkTarget(b, a));
        }

        [TestMethod]
        public void AMissingStructureIsRefused() =>
            Assert.IsNotNull(StructureLinkViewModelBase.StructureLinkRefusal(null, Make(1)));
    }
}
