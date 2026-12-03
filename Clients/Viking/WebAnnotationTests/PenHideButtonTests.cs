using System;
using System.IO;
using Path = System.IO.Path;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WebAnnotation;
using WebAnnotation.UI;
using WebAnnotation.WPF.Forms;
using AnnotationSettings = WebAnnotation.Global.AnnotationSettings;

namespace WebAnnotationTests
{
    /// <summary>
    /// The closed-eye hide button drawn on annotations in pen mode: half the size of the overlapped-link markers, placed just
    /// outside the annotation's upper-right edge clear of the markers, hiding its annotation exactly as Del does, and its
    /// "never show" preference.
    /// </summary>
    [TestClass]
    public class PenHideButtonTests
    {
        /// <summary>World to screen at 2 pixels per world unit, y flipped as on screen.</summary>
        private static Vector2 ToScreen(Vector2 world) => new(world.X * 2, 1000 - world.Y * 2);

        [TestMethod]
        public void EyeIsHalfTheLinkMarkerSize()
        {
            Circle circle = new(new Vector2(100, 100), 60);
            Assert.IsTrue(PenHideButtonLayout.TryPlace(circle.BoundingBox, circle, ToScreen, out _, out double radius));

            double markerPixels = LabelLayout.CircleMarkerRadius * 60 * 2;
            Assert.AreEqual(markerPixels / 2, radius, 1e-9);
            Assert.AreEqual(10.0, radius, 1e-9);
        }

        [TestMethod]
        public void EyeOnACircleSitsOutsideItsUpperRightEdgeClearOfTheMarkers()
        {
            Circle circle = new(new Vector2(100, 100), 60);
            PenHideButtonLayout.TryPlace(circle.BoundingBox, circle, ToScreen, out Vector2 center, out double radius);

            Vector2 circleCenter = ToScreen(circle.Center);
            double circleRadius = 120;
            Assert.IsTrue(center.X > circleCenter.X && center.Y < circleCenter.Y, "up and right on screen");
            Assert.AreEqual(circleRadius + radius, Vector2.Distance(center, circleCenter), 1e-9, "touches the outline from outside");

            // Link markers lie on an arc at 0.75 of the radius with radius 1/6, so all are inside 0.92 of the circle.
            double outermostMarker = (0.75 + LabelLayout.CircleMarkerRadius) * circleRadius;
            Assert.IsTrue(Vector2.Distance(center, circleCenter) - radius >= outermostMarker);
        }

        [TestMethod]
        public void EyeOnOtherShapesSitsOnTheBoundingBoxUpperRightCorner()
        {
            Rectangle box = new(new Vector2(0, 0), new Vector2(120, 60));
            Assert.IsTrue(PenHideButtonLayout.TryPlace(box, null, ToScreen, out Vector2 center, out double radius));

            Assert.AreEqual(240, center.X, 1e-9);
            Assert.AreEqual(1000 - 120, center.Y, 1e-9);
            Assert.AreEqual(LabelLayout.CircleMarkerRadius * 30 * 2 / 2, radius, 1e-9);
        }

        [TestMethod]
        public void TooSmallToAimAtIsNotShown()
        {
            Circle circle = new(new Vector2(0, 0), 6);
            Assert.IsFalse(PenHideButtonLayout.TryPlace(circle.BoundingBox, circle, ToScreen, out _, out _));
        }

        [TestMethod]
        public void HitTestIsTheDisc()
        {
            Vector2 center = new(50, 50);
            Assert.IsTrue(PenHideButtonLayout.Contains(center, 5, 53, 54));
            Assert.IsFalse(PenHideButtonLayout.Contains(center, 5, 54, 54));
        }

        [TestMethod]
        public void GlyphIsALidWithLashesInsideTheDisc()
        {
            Vector2[][] strokes = PenHideButtonLayout.Glyph();
            Assert.AreEqual(5, strokes.Length, "one lid arc and four lashes");
            Assert.IsTrue(strokes.SelectMany(s => s).All(p => p.X * p.X + p.Y * p.Y < 1), "inside the ring");
        }

        /// <summary>
        /// The eye's press and Del run the same hide (<c>HideLocation</c>), so it lasts as long, fades back the same way and
        /// Insert restores it; the eye's press is a single click with no confirm.
        /// </summary>
        [TestMethod]
        public void ClickHidesExactlyAsDelDoes()
        {
            string overlay = File.ReadAllText(SourceFile("AnnotationOverlay.cs"));
            string eye = File.ReadAllText(SourceFile("AnnotationOverlay.PenHideButtons.cs"));

            string del = Regex.Match(overlay, @"private void HideAnnotationUnderMouse\(\)[\s\S]*?\n        }\n").Value;
            StringAssert.Contains(del, "HideLocation(target);");
            StringAssert.Contains(del, "?.Owner is LocationCanvasView eyeLocation", "Del over an eye hides that eye's annotation");

            string press = Regex.Match(eye, @"private CanvasButton\? PenHideButtonAt[\s\S]*?\n        }\n").Value;
            StringAssert.Contains(press, "HideLocation(view);");
            StringAssert.Contains(press, "press.IsPrimary");

            string hide = Regex.Match(overlay, @"internal void HideLocation\(object target\)[\s\S]*?\n        }\n").Value;
            StringAssert.Contains(hide, "Global.AnnotationSettings.HideAnnotationSeconds");
            StringAssert.Contains(hide, "hiddenAnnotations.Hide(target, hideFor)");
        }

        [TestMethod]
        public void HiddenLocationComesBackWithInsert()
        {
            TemporarilyHiddenAnnotations hidden = new();
            hidden.Hide(7L, TimeSpan.FromSeconds(30));
            Assert.IsTrue(hidden.IsHidden(7L));
            Assert.IsTrue(hidden.Restore(7L));
        }

        [TestMethod]
        public void PreferenceDefaultsOnAndMatchesTheSetting()
        {
            Assert.IsTrue(AnnotationSettings.DEFAULT_PEN_HIDE_BUTTONS_ENABLED);
            PropertyInfo setting = typeof(WebAnnotation.Properties.Settings).GetProperty(nameof(AnnotationSettings.PenHideButtonsEnabled))!;
            var attribute = setting.GetCustomAttribute<System.Configuration.DefaultSettingValueAttribute>()!;
            Assert.AreEqual("True", attribute.Value);
        }

        [TestMethod]
        public void ResetToDefaultsTurnsTheEyesBackOn()
        {
            var vm = new AnnotationPreferencesDialogViewModel { PenHideButtonsEnabled = false };
            vm.ResetToDefaults();
            Assert.IsTrue(vm.PenHideButtonsEnabled);
        }

        [TestMethod]
        public void RevertToOriginalRestoresTheAppliedValue()
        {
            var vm = new AnnotationPreferencesDialogViewModel { PenHideButtonsEnabled = false };
            vm.Apply();
            vm.PenHideButtonsEnabled = true;
            vm.RevertToOriginal();
            Assert.IsFalse(vm.PenHideButtonsEnabled);
        }

        private static string SourceFile(string name, [CallerFilePath] string thisSourceFile = "") =>
            Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisSourceFile) ?? "", @"..\WebAnnotation\UI", name));
    }
}
