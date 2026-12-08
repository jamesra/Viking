using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.Common;
using WebAnnotation.UI;
using WebAnnotationModel;

namespace WebAnnotationTests
{
    /// <summary>
    /// The structure Properties Links page (review q001065): it lists every link of the structure with the structure at the
    /// other end and the direction, whatever sections the two ends are on.
    /// </summary>
    [TestClass]
    public class StructureLinksPageTests
    {
        [TestMethod]
        public void RowsNameTheOtherEndAndTheDirection()
        {
            StructureLinkObj outgoing = new(10, 30, false);
            StructureLinkObj incoming = new(20, 10, false);
            StructureLinkObj both = new(10, 5, true);

            var rows = StructureLinksPage.Rows(10, [outgoing, incoming, both]);

            CollectionAssert.AreEqual(new long[] { 5, 20, 30 }, rows.Select(r => r.OtherID).ToArray(), "sorted by the other structure");
            CollectionAssert.AreEqual(new[] { "Both ways", "From", "To" }, rows.Select(r => r.Direction).ToArray());
            Assert.AreSame(incoming, rows[1].Link);
        }

        [TestMethod]
        public void PageIsRegisteredForStructures()
        {
            PropertyPageAttribute attribute = (PropertyPageAttribute)typeof(StructureLinksPage)
                .GetCustomAttributes(typeof(PropertyPageAttribute), false).Single();
            Assert.IsNotNull(attribute);
        }
    }
}
