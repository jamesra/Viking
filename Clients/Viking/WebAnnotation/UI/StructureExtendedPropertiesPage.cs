using System;
using System.Diagnostics;
using Viking.Common;
using WebAnnotation.ViewModel;


namespace WebAnnotation.UI
{
    /// <summary>
    /// Property page that exposes the <see cref="Structure.Confidence"/> and
    /// <see cref="Structure.Verified"/> fields for editing.  Registered as page index 6 on
    /// <see cref="Structure"/> via <see cref="PropertyPageAttribute"/>.
    /// </summary>
    [PropertyPage(typeof(Structure), 6)]
    public partial class StructureExtendedPropertiesPage : Viking.UI.BaseClasses.PropertyPageBase
    {
        private Structure? Obj;

        /// <summary>
        /// The <see cref="Structure.Confidence"/> value as it arrived from the server, stored before
        /// the spinner clips or rounds it.  Used by <see cref="OnSaveChanges"/> to avoid an
        /// unnecessary double→decimal→double conversion when the user did not touch the spinner.
        /// </summary>
        private double _originalConfidence;

        /// <summary>Initialises the page and sets the tab title to "Misc".</summary>
        public StructureExtendedPropertiesPage()
        {
            Title = "Misc";
            InitializeComponent();
        }

        /// <summary>
        /// Returns the <c>decimal</c> value to load into the spinner: <paramref name="confidence"/>
        /// clamped to [<paramref name="minimum"/>, <paramref name="maximum"/>].
        /// Prevents <see cref="ArgumentOutOfRangeException"/> when a server value arrives outside the
        /// spinner's configured range (e.g. a stale −1 or an unnormalised value above 1).
        /// </summary>
        /// <param name="confidence">Raw confidence from the server.</param>
        /// <param name="minimum">Spinner minimum (normally 0).</param>
        /// <param name="maximum">Spinner maximum (normally 1).</param>
        internal static decimal DisplayValue(double confidence, decimal minimum, decimal maximum)
            => Math.Max(minimum, Math.Min(maximum, (decimal)confidence));

        /// <summary>
        /// Returns the confidence to persist on save.
        /// <para>
        /// When <paramref name="displayedValue"/> equals the clamped projection of
        /// <paramref name="originalConfidence"/> (i.e. the user did not edit the spinner), the
        /// original <c>double</c> is returned unchanged — preserving any precision beyond the
        /// spinner's two decimal places and avoiding spurious server writes.  Otherwise the
        /// spinner's current value is returned as a <c>double</c>.
        /// </para>
        /// </summary>
        /// <param name="originalConfidence">Value stored in <see cref="_originalConfidence"/>.</param>
        /// <param name="displayedValue">Current <c>numConfidence.Value</c>.</param>
        /// <param name="minimum">Spinner minimum.</param>
        /// <param name="maximum">Spinner maximum.</param>
        internal static double SavedConfidence(
            double originalConfidence, decimal displayedValue, decimal minimum, decimal maximum)
        {
            decimal clamped = DisplayValue(originalConfidence, minimum, maximum);
            return displayedValue == clamped ? originalConfidence : (double)displayedValue;
        }

        /// <inheritdoc/>
        protected override void OnShowObject(object Object)
        {
            Obj = Object as Structure;
            Debug.Assert(Obj != null);

            checkVerified.Checked = Obj.Verified;
            _originalConfidence = Obj.Confidence;
            numConfidence.Value = DisplayValue(_originalConfidence, numConfidence.Minimum, numConfidence.Maximum);
        }

        /// <inheritdoc/>
        protected override void OnSaveChanges()
        {
            Obj!.Verified = checkVerified.Checked;
            Obj.Confidence = SavedConfidence(
                _originalConfidence, numConfidence.Value, numConfidence.Minimum, numConfidence.Maximum);
        }
    }
}
