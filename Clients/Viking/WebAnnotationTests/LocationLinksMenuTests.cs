using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WebAnnotation.ViewModel;

namespace WebAnnotationTests
{
    /// <summary>The location menu's Links rows: "section: location", sorted by section then ID (review q001265).</summary>
    [TestClass]
    public class LocationLinksMenuTests
    {
        [TestMethod]
        public void RowsSortBySectionThenLocationAndUnreadablePartnersGoLast()
        {
            var rows = LocationLinksMenu.Rows([(883594L, 170L), (12L, null), (900L, 3L), (500L, 170L), (900L, 3L)]);

            CollectionAssert.AreEqual(new[] { "3: 900", "170: 500", "170: 883594", "?: 12" }, rows.Select(r => r.Label).ToArray());
            Assert.IsNull(rows[3].Section);
        }
    }
}
