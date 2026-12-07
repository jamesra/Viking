using Microsoft.VisualStudio.TestTools.UnitTesting;
using WebAnnotation;

namespace WebAnnotationTests
{
    /// <summary>
    /// Backspace returns to the last edited location and keeps it, so Enter still carries on from it; F12, Ctrl+G and
    /// Open Last Modified Location forget it (Docs RC).
    /// </summary>
    [TestClass]
    public class LastEditedJumpTests
    {
        [TestMethod]
        public void BackspaceKeepsTheLastEditedLocation()
        {
            Assert.AreEqual(42L, AnnotationOverlay.NextLastEditedAnnotationID(42, keepLastEdited: true));
        }

        [TestMethod]
        public void OtherJumpsForgetTheLastEditedLocation()
        {
            Assert.IsNull(AnnotationOverlay.NextLastEditedAnnotationID(42, keepLastEdited: false));
            Assert.IsNull(AnnotationOverlay.NextLastEditedAnnotationID(null, keepLastEdited: true));
        }

        [TestMethod]
        public void LastModifiedNotFoundMessageNamesBothCauses()
        {
            StringAssert.Contains(AnnotationOverlay.LastModifiedNotFoundMessage, "under your name");
            StringAssert.Contains(AnnotationOverlay.LastModifiedNotFoundMessage, "server could not answer");
        }
    }
}
