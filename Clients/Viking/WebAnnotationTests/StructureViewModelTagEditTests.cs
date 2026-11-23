using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;
using System.Threading.Tasks;
using Viking.AnnotationServiceTypes.Interfaces;
using WebAnnotationModel.Objects;

namespace WebAnnotationTests
{
    /// <summary>
    /// Pins that the tags the structure General property page assigns through
    /// <see cref="WebAnnotation.ViewModel.Structure.Attributes"/> are a user edit, so the structure is queued for Save.
    /// Assigned as server values (<see cref="StructureObj.SetAttributes"/>) they left the structure unqueued and the
    /// page's Save sent nothing. Structures are built from an ID and type ID, so no store or server is touched.
    /// </summary>
    [TestClass]
    public class StructureViewModelTagEditTests
    {
        [TestMethod]
        public async Task AssigningTagsQueuesTheStructureForSave()
        {
            StructureObj model = new(11, 1);
            await model.SetAttributes([new ObjAttribute("Server", "")]);
            Assert.AreEqual(DBACTION.NONE, model.DBAction, "tags from the server are not an edit");

            // The setter drops its task. Nothing else holds the tag set here, so the edit is complete when it returns,
            // as it must be for the property sheet, which saves as soon as its pages have assigned their values.
            new WebAnnotation.ViewModel.Structure(model).Attributes = [new ObjAttribute("Rod", "2")];

            CollectionAssert.AreEqual(new[] { "Rod" }, model.Attributes.Select(a => a.Name).ToArray());
            Assert.AreEqual(DBACTION.UPDATE, model.DBAction, "the property page's tags must be sent by the next Save");
        }
    }
}
