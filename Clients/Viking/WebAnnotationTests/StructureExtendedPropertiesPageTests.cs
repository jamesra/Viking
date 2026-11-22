using System.Reflection;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.Common;
using WebAnnotation.UI;
using WebAnnotation.ViewModel;
using WebAnnotationModel;
using ServiceStructure = AnnotationService.Types.Structure;

namespace WebAnnotationTests
{
    /// <summary>
    /// Pins the clamping and precision-preservation logic of <see cref="StructureExtendedPropertiesPage"/>:
    /// <list type="bullet">
    ///   <item>Calling ShowObject with a server Confidence outside [0, 1] previously threw
    ///   <see cref="System.ArgumentOutOfRangeException"/>; it now clamps silently.</item>
    ///   <item>When the user does not touch the spinner, SaveChanges returns the original
    ///   <c>double</c> without routing it through the two-decimal-place spinner representation,
    ///   so a high-precision server value round-trips exactly.</item>
    /// </list>
    /// </summary>
    [TestClass]
    public class StructureExtendedPropertiesPageTests
    {
        /// <summary>
        /// Creates a lightweight <see cref="Structure"/> view-model backed by a plain data object.
        /// Does not touch any annotation store; safe to call in unit tests.
        /// </summary>
        private static Structure MakeStructure(double confidence)
        {
            // StructureObj(ServiceStructure) only iterates Links if non-null; safe with null Links.
            var data = new ServiceStructure { Confidence = confidence };
            return new Structure(new StructureObj(data));
        }

        // ── Static-method unit tests ─────────────────────────────────────────────────────────────

        [TestMethod]
        public void DisplayValue_ClampsAboveMax()
        {
            decimal result = StructureExtendedPropertiesPage.DisplayValue(1.5, 0m, 1m);
            Assert.AreEqual(1m, result);
        }

        [TestMethod]
        public void DisplayValue_ClampsBelowMin()
        {
            decimal result = StructureExtendedPropertiesPage.DisplayValue(-0.5, 0m, 1m);
            Assert.AreEqual(0m, result);
        }

        [TestMethod]
        public void DisplayValue_InRange_PassesThrough()
        {
            decimal result = StructureExtendedPropertiesPage.DisplayValue(0.75, 0m, 1m);
            Assert.AreEqual(0.75m, result);
        }

        /// <summary>
        /// When the spinner has not moved away from its initial clamped position, SavedConfidence
        /// must return the original double verbatim — no loss through decimal rounding.
        /// Uses 1.0/3.0, which does not round-trip through double→decimal→double (loses ~1.5e-17).
        /// </summary>
        [TestMethod]
        public void SavedConfidence_UnchangedSpinner_PreservesOriginalDoublePrecision()
        {
            const double original = 1.0 / 3.0;
            decimal min = 0m, max = 1m;
            decimal displayed = StructureExtendedPropertiesPage.DisplayValue(original, min, max);

            double saved = StructureExtendedPropertiesPage.SavedConfidence(original, displayed, min, max);

            Assert.AreEqual(original, saved, 0.0,
                "Round-tripping through decimal must not alter the original double when the user did not edit.");
        }

        [TestMethod]
        public void SavedConfidence_EditedSpinner_SavesSpinnerValue()
        {
            decimal min = 0m, max = 1m;

            // Simulate user editing to 0.80.
            double saved = StructureExtendedPropertiesPage.SavedConfidence(0.5, 0.80m, min, max);

            Assert.AreEqual(0.80, saved, 1e-10);
        }

        [TestMethod]
        public void SavedConfidence_OutOfRangeAndUnchanged_PreservesOriginalOutOfRangeValue()
        {
            // A server value of 1.5 is out of range; clamped to 1.0 on show.
            // If the user does not touch the spinner, SaveChanges must still return 1.5 so the
            // out-of-range value is not silently corrected on a view-only open.
            decimal min = 0m, max = 1m;
            decimal displayed = StructureExtendedPropertiesPage.DisplayValue(1.5, min, max); // = 1.0m

            double saved = StructureExtendedPropertiesPage.SavedConfidence(1.5, displayed, min, max);

            Assert.AreEqual(1.5, saved, 0.0);
        }

        // ── Integration tests ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// ShowObject used to throw <see cref="System.ArgumentOutOfRangeException"/> when Confidence
        /// was above the spinner's maximum (1.0).  After the fix it clamps and returns normally.
        /// </summary>
        [TestMethod]
        public void ShowObject_ConfidenceAboveMax_DoesNotThrow()
        {
            using var page = new StructureExtendedPropertiesPage();
            var structure = MakeStructure(1.5);
            ((IPropertyPage)page).ShowObject(structure);   // must not throw
        }

        [TestMethod]
        public void ShowObject_ConfidenceBelowMin_DoesNotThrow()
        {
            using var page = new StructureExtendedPropertiesPage();
            var structure = MakeStructure(-0.5);
            ((IPropertyPage)page).ShowObject(structure);   // must not throw
        }

        /// <summary>
        /// When the user views properties without editing the spinner, the high-precision server
        /// confidence value must survive the round-trip unchanged.
        /// </summary>
        [TestMethod]
        public void SaveChanges_NoEdit_PreservesHighPrecisionConfidence()
        {
            const double precision = 1.0 / 3.0;
            using var page = new StructureExtendedPropertiesPage();
            var structure = MakeStructure(precision);
            ((IPropertyPage)page).ShowObject(structure);

            ((IPropertyPage)page).OnSaveChanges();

            Assert.AreEqual(precision, structure.Confidence, 0.0,
                "Confidence must not be altered when the user did not edit the spinner.");
        }

        /// <summary>
        /// When the user moves the spinner, SaveChanges stores the new value.
        /// </summary>
        [TestMethod]
        public void SaveChanges_AfterEdit_SavesSpinnerValue()
        {
            using var page = new StructureExtendedPropertiesPage();
            var structure = MakeStructure(0.5);
            ((IPropertyPage)page).ShowObject(structure);

            // Simulate user editing the spinner to 0.80.
            var spinnerField = typeof(StructureExtendedPropertiesPage)
                .GetField("numConfidence", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var spinner = (NumericUpDown)spinnerField.GetValue(page)!;
            spinner.Value = 0.80m;

            ((IPropertyPage)page).OnSaveChanges();

            Assert.AreEqual(0.80, structure.Confidence, 1e-10);
        }
    }
}
