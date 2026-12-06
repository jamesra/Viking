using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace VikingCoreTests
{
    /// <summary>
    /// Reset to Defaults in Viewer Preferences gives a new install's values: each Default constant equals the user setting's
    /// DefaultSettingValue in NGVV Settings.Designer.cs (Docs RC, 2026-12-06: opacity, min opacity and sort interval differed).
    /// </summary>
    [TestClass]
    public class ViewerPreferencesDefaultsTests
    {
        [DataTestMethod]
        [DataRow("DefaultSectionNumberOverlayCount", "SectionNumberOverlayCount")]
        [DataRow("DefaultSectionNumberOverlayEnabled", "SectionNumberOverlayEnabled")]
        [DataRow("DefaultSectionNumberOverlayEnabledImageStacks", "SectionNumberOverlayEnabledImageStacks")]
        [DataRow("DefaultAcceleration", "SectionNumberOverlayAcceleration")]
        [DataRow("DefaultOpacity", "SectionNumberOverlayOpacity")]
        [DataRow("DefaultMinOpacityNonCenter", "SectionNumberOverlayMinOpacityNonCenter")]
        [DataRow("DefaultCenterMagnification", "SectionNumberOverlayCenterMagnification")]
        [DataRow("DefaultPidProportionalGain", "SectionNumberOverlayPidProportionalGain")]
        [DataRow("DefaultPidDerivativeGain", "SectionNumberOverlayPidDerivativeGain")]
        [DataRow("DefaultPidIntegralGain", "SectionNumberOverlayPidIntegralGain")]
        [DataRow("DefaultPidVelocityThreshold", "SectionNumberOverlayPidVelocityThreshold")]
        [DataRow("DefaultPidPositionThreshold", "SectionNumberOverlayPidPositionThreshold")]
        [DataRow("DefaultTextureLoadingWindow", "TextureLoadingWindow")]
        [DataRow("DefaultMinTexturesToLoadFromQueue", "MinTexturesToLoadFromQueue")]
        [DataRow("DefaultVisibleTileSortIntervalMs", "VisibleTileSortIntervalMs")]
        [DataRow("DefaultMaxConcurrentTextureRequests", "MaxConcurrentTextureRequests")]
        public void ResetValueIsTheInstallDefault(string constant, string setting)
        {
            object reset = typeof(Viking.UI.WPF.Forms.ViewerPreferencesDialogViewModel)
                .GetField(constant, BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            PropertyInfo property = typeof(Viking.Properties.Settings).GetProperty(setting)!;
            string text = property.GetCustomAttribute<System.Configuration.DefaultSettingValueAttribute>()!.Value;
            object install = Convert.ChangeType(text, property.PropertyType, CultureInfo.InvariantCulture);
            Assert.AreEqual(Convert.ChangeType(install, reset.GetType(), CultureInfo.InvariantCulture), reset, $"{constant} vs {setting}");
        }
    }
}
