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
    /// The closed-eye hide button drawn on annotations in pen mode: half the size of the overlapped-link markers, placed inside
    /// the shape it marks (polylines: on the longest segment), hiding its annotation exactly as Del does, and its
    /// "never show" preference.
    /// </summary>
    [TestClass]
    public class PenHideButtonTests
    {
        /// <summary>World to screen at 2 pixels per world unit, y flipped as on screen.</summary>
        private static Vector2 ToScreen(Vector2 world) => new(world.X * 2, 1000 - world.Y * 2);

        [TestMethod]
        public void EyeInsideACircleIsAtItsCentreThreeQuartersOfTheLinkMarkerSize()
        {
            Circle circle = new(new Vector2(100, 100), 60);
            (Vector2 world, double worldRadius) = PenHideButtonLayout.InsideCircle(circle);
            Assert.IsTrue(PenHideButtonLayout.TryPlace(world, worldRadius, ToScreen, out Vector2 center, out double radius));

            Assert.AreEqual(ToScreen(circle.Center), center);
            Assert.AreEqual(LabelLayout.CircleMarkerRadius * 60 * 2 * 0.5 * PenHideButtonLayout.SizeScale, radius, 1e-9, "half the marker, then scaled up");
            Assert.AreEqual(18.75, radius, 1e-9);
        }

        [TestMethod]
        public void EyeOnACircleSitsJustOutsideItsRimAtTheTopRight()
        {
            Circle circle = new(new Vector2(100, 100), 60);
            (Vector2 center, double radius) = PenHideButtonLayout.OnRim(circle, new Vector2(1, 1), (_, _) => true);

            Assert.AreEqual(PenHideButtonLayout.InsideCircle(circle).Radius, radius, 1e-9, "the same size as before");
            Assert.AreEqual(60 + radius * (1 + PenHideButtonLayout.RimGap), Vector2.Distance(center, circle.Center), 1e-9, "outside the rim, a small gap from it");
            Assert.AreEqual(center.X - 100, center.Y - 100, 1e-9, "at 45 degrees");
            Assert.IsTrue(center.X > 100 && center.Y > 100, "up and to the right (world y is up)");
        }

        [TestMethod]
        public void EyeOnACircleMovesAroundTheRimToTheNearestClearSpot()
        {
            Circle circle = new(new Vector2(0, 0), 60);
            // A neighbour covers the top right quarter: 30 to 90 degrees and 0 touch it; -15 (60 degrees from the top
            // right, tried before 105) is the nearest clear step.
            (Vector2 center, _) = PenHideButtonLayout.OnRim(circle, new Vector2(1, 1), (spot, r) => !(spot.X > -r && spot.Y > -r));
            Assert.AreEqual(-15, Math.Atan2(center.Y, center.X) * 180 / Math.PI, 1e-6);

            // An adjacent section's small circle on the rim at the top right (R 19445 beside C 15320, user 2026-12-04):
            // 30 and 60 degrees still touch it, 15 is the nearest clear step.
            Circle marker = new(new Vector2(60 * Math.Cos(Math.PI / 4), 60 * Math.Sin(Math.PI / 4)), 20);
            (Vector2 beside, _) = PenHideButtonLayout.OnRim(circle, new Vector2(1, 1),
                (spot, r) => Vector2.Distance(spot, marker.Center) >= r + marker.Radius);
            Assert.AreEqual(15, Math.Atan2(beside.Y, beside.X) * 180 / Math.PI, 1e-6);

            // Nowhere clear: the top right anyway.
            (Vector2 fallback, _) = PenHideButtonLayout.OnRim(circle, new Vector2(1, 1), (_, _) => false);
            Assert.AreEqual(fallback.X, fallback.Y, 1e-9);
            Assert.IsTrue(fallback.X > 0);
        }


        [TestMethod]
        public void EyeOnAPolygonIsInsideIt()
        {
            // An L: the bounding-box centre (60, 60) is outside it.
            Polygon l = new([new(0, 0), new(120, 0), new(120, 40), new(40, 40), new(40, 120), new(0, 120), new(0, 0)]);
            (Vector2 center, double radius) = PenHideButtonLayout.InsidePolygon(l);

            Assert.IsTrue(l.Contains(new Circle(center, radius)), "the whole eye is inside");
            Assert.IsTrue(radius > 0);
        }

        [TestMethod]
        public void EyeOnAPolylineIsAtTheLongestSegmentsMidpointOneAndAHalfVertices()
        {
            Vector2[] line = [new(0, 0), new(10, 0), new(10, 100), new(20, 100)];
            (Vector2 Center, double Radius)? spot = PenHideButtonLayout.OnLongestSegment(line, 5);

            Assert.IsNotNull(spot);
            Assert.AreEqual(new Vector2(10, 50), spot.Value.Center);
            Assert.AreEqual(5 * PenHideButtonLayout.SizeScale, spot.Value.Radius, 1e-9);
        }

        [TestMethod]
        public void PolylineWithNoRoomForTheEyeGetsNone()
        {
            // Room needed: the eye's diameter (18.75) plus a vertex radius (5) at each end.
            Vector2[] line = [new(0, 0), new(28, 0), new(28, 28)];
            Assert.IsNull(PenHideButtonLayout.OnLongestSegment(line, 5), "28 < 28.75");
            Assert.IsNotNull(PenHideButtonLayout.OnLongestSegment([new(0, 0), new(29, 0)], 5));
        }

        [TestMethod]
        public void TooSmallToAimAtIsNotShown()
        {
            Circle circle = new(new Vector2(0, 0), 6);
            (Vector2 world, double worldRadius) = PenHideButtonLayout.InsideCircle(circle);
            Assert.IsFalse(PenHideButtonLayout.TryPlace(world, worldRadius, ToScreen, out _, out _));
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
            StringAssert.Contains(hide, "hiddenAnnotations.Hide(target, hideFor, fadeOut)");
            StringAssert.Contains(hide, "Global.AnnotationSettings.HideFadeOutMs");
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
