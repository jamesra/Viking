using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace VikingCoreTests
{
    /// <summary>
    /// Reset to Defaults in Viewer Preferences gives a new install's values: every public <c>Default*</c> constant on the view
    /// model equals the DefaultSettingValue of its user setting in NGVV Settings.Designer.cs (Docs RC, 2026-12-06: opacity, min
    /// opacity and sort interval differed). The pairs are found by name, so a new constant is checked without a new row.
    /// </summary>
    [TestClass]
    public class ViewerPreferencesDefaultsTests
    {
        /// <summary>The setting a constant <c>Default&lt;X&gt;</c> belongs to: <c>X</c>, or <c>SectionNumberOverlay&lt;X&gt;</c>.</summary>
        private static PropertyInfo? SettingFor(string constant)
        {
            string x = constant.Substring("Default".Length);
            return typeof(Viking.Properties.Settings).GetProperty(x)
                ?? typeof(Viking.Properties.Settings).GetProperty("SectionNumberOverlay" + x);
        }

        private static IEnumerable<FieldInfo> DefaultConstants() =>
            typeof(Viking.UI.WPF.Forms.ViewerPreferencesDialogViewModel)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.IsLiteral && f.Name.StartsWith("Default", StringComparison.Ordinal));

        [TestMethod]
        public void EveryDefaultConstantHasASetting()
        {
            string[] orphans = [.. DefaultConstants().Where(f => SettingFor(f.Name) is null).Select(f => f.Name)];
            Assert.AreEqual(0, orphans.Length, "No user setting for: " + string.Join(", ", orphans));
            Assert.IsTrue(DefaultConstants().Count() >= 14, "the constants were found");
        }

        [TestMethod]
        public void EveryResetValueIsTheInstallDefault()
        {
            foreach (FieldInfo constant in DefaultConstants())
            {
                PropertyInfo? property = SettingFor(constant.Name);
                if (property is null)
                    continue; // reported by EveryDefaultConstantHasASetting

                object reset = constant.GetValue(null)!;
                string text = property.GetCustomAttribute<System.Configuration.DefaultSettingValueAttribute>()!.Value;
                object install = Convert.ChangeType(text, property.PropertyType, CultureInfo.InvariantCulture);
                Assert.AreEqual(Convert.ChangeType(install, reset.GetType(), CultureInfo.InvariantCulture), reset,
                    $"{constant.Name} vs {property.Name}");
            }
        }
    }
}
