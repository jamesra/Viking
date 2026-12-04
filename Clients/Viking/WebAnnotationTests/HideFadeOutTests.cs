using System;
using System.Linq;
using System.Reflection;
using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WebAnnotation;
using WebAnnotation.UI;
using WebAnnotation.WPF.Forms;
using AnnotationSettings = WebAnnotation.Global.AnnotationSettings;

namespace WebAnnotationTests
{
    /// <summary>
    /// Del and the closed eye fade an annotation out over a set time; the eye opens under the cursor and, when clicked,
    /// closes so it is shut 100 ms before the fade-out ends.
    /// </summary>
    [TestClass]
    public class HideFadeOutTests
    {
        private static readonly DateTime T0 = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);

        [TestMethod]
        public void FadesOutOverTheSetTimeAndIsUnpickableAtOnce()
        {
            DateTime now = T0;
            TemporarilyHiddenAnnotations hidden = new(() => now);
            hidden.Hide(1L, TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(500));

            Assert.IsTrue(hidden.IsHidden(1L), "not pickable while it fades out");
            Assert.AreEqual(1f, hidden.FadeIn(1L), 1e-6);
            now = T0.AddMilliseconds(250);
            float half = hidden.FadeIn(1L);
            Assert.IsTrue(half > 0f && half < 1f);
            Assert.IsNotNull(hidden.TimeUntilNextRedraw());
            Assert.IsTrue(hidden.TimeUntilNextRedraw() <= TemporarilyHiddenAnnotations.FadeFrameInterval, "animates while fading out");
            now = T0.AddMilliseconds(500);
            Assert.AreEqual(0f, hidden.FadeIn(1L), 1e-6);
        }

        [TestMethod]
        public void ZeroFadeOutHidesAtOnce()
        {
            DateTime now = T0;
            TemporarilyHiddenAnnotations hidden = new(() => now);
            hidden.Hide(1L, TimeSpan.FromSeconds(30), TimeSpan.Zero);
            Assert.AreEqual(0f, hidden.FadeIn(1L));
        }

        [TestMethod]
        public void TweenEasesToItsTargetAndKeepsItsTimeWhenAskedAgain()
        {
            DateTime now = T0;
            IconTween tween = new(0, () => now);
            tween.AnimateTo(1, TimeSpan.FromMilliseconds(200));
            now = T0.AddMilliseconds(100);
            Assert.AreEqual(0.5, tween.Value, 1e-9, "smoothstep is half way at half time");
            tween.AnimateTo(1, TimeSpan.FromMilliseconds(5000));
            now = T0.AddMilliseconds(200);
            Assert.AreEqual(1, tween.Value, 1e-9);
            Assert.IsFalse(tween.IsRunning);
        }

        [TestMethod]
        public void TweenReversesFromWhereItIs()
        {
            DateTime now = T0;
            IconTween tween = new(0, () => now);
            tween.AnimateTo(1, TimeSpan.FromMilliseconds(200));
            now = T0.AddMilliseconds(100);
            tween.AnimateTo(0, TimeSpan.FromMilliseconds(100));
            Assert.AreEqual(0.5, tween.Value, 1e-9, "no jump");
        }

        [TestMethod]
        public void AnimationsDropIconsAtRest()
        {
            DateTime now = T0;
            IconAnimations<long> eyes = new(0, () => now);
            Assert.AreEqual(0, eyes.Value(5));
            eyes.AnimateTo(5, 1, TimeSpan.FromMilliseconds(100));
            Assert.IsTrue(eyes.AnyRunning());
            eyes.AnimateTo(5, 0, TimeSpan.FromMilliseconds(100));
            now = T0.AddSeconds(1);
            Assert.IsFalse(eyes.AnyRunning());
            Assert.AreEqual(0, eyes.Value(5));
        }

        [TestMethod]
        public void ClickedEyeIsShutBeforeTheFadeOutEnds()
        {
            Assert.AreEqual(TimeSpan.FromMilliseconds(400), PenHideButtonLayout.CloseTime(TimeSpan.FromMilliseconds(500)));
            Assert.AreEqual(TimeSpan.Zero, PenHideButtonLayout.CloseTime(TimeSpan.FromMilliseconds(100)));
            Assert.AreEqual(TimeSpan.Zero, PenHideButtonLayout.CloseTime(TimeSpan.Zero));
        }

        [TestMethod]
        public void GlyphOpensFromTheClosedLid()
        {
            Vector2[][] closed = PenHideButtonLayout.Glyph(0);
            Vector2[][] open = PenHideButtonLayout.Glyph(1);
            Assert.AreEqual(5, closed.Length, "lid and four lashes");
            Assert.AreEqual(2, open.Length, "upper and lower lids, no lashes");
            foreach (double o in new[] { 0, 0.3, 0.7, 1 })
                Assert.IsTrue(PenHideButtonLayout.Glyph(o).SelectMany(s => s).All(p => p.X * p.X + p.Y * p.Y < 1), $"inside the ring at {o}");
        }

        [TestMethod]
        public void LowerLidStaysFixedAndTheIrisSitsInTheOpening()
        {
            Vector2[] lowerClosed = PenHideButtonLayout.Glyph(0)[0];
            foreach (double o in new[] { 0.3, 0.6, 1 })
                CollectionAssert.AreEqual(lowerClosed, PenHideButtonLayout.Glyph(o)[0], $"lower lid at {o}");

            Vector2 upperMiddle = PenHideButtonLayout.Glyph(1)[1][5];
            Vector2 lowerMiddle = lowerClosed[5];
            double top = PenHideButtonLayout.IrisCenter.Y - PenHideButtonLayout.IrisRadius;
            double bottom = PenHideButtonLayout.IrisCenter.Y + PenHideButtonLayout.IrisRadius;
            Assert.IsTrue(top >= upperMiddle.Y - 1e-9 && bottom <= lowerMiddle.Y + 1e-9, "the whole iris fits the open eye");
            Assert.IsTrue(PenHideButtonLayout.PupilRadius < PenHideButtonLayout.IrisRadius);
        }

        private static double TriangleArea(Vector2[] t) =>
            Math.Abs((t[1].X - t[0].X) * (t[2].Y - t[0].Y) - (t[2].X - t[0].X) * (t[1].Y - t[0].Y)) / 2;

        [TestMethod]
        public void ClosedEyeTextureDrawsTheClosedGlyphAtEveryMipLevel()
        {
            foreach (int size in new[] { 128, 64, 32, 16, 8 })
            {
                float[] coverage = PenHideButtonLayout.RasterizeClosedEye(size);
                Assert.AreEqual(size * size, coverage.Length);
                Assert.IsTrue(coverage.All(c => c >= 0 && c <= 1), $"coverage in range at {size}");

                // The closed lid's lowest point (t = 0) is solid; the corners of the square are empty.
                Vector2 lid = PenHideButtonLayout.Glyph(0)[0][5];
                int col = (int)((lid.X + 1) * size / 2), row = Math.Min(size - 1, (int)((lid.Y + 1) * size / 2));
                Assert.IsTrue(coverage[row * size + col] > 0.5, $"lid drawn at {size}");
                Assert.AreEqual(0, coverage[0], $"top-left corner clear at {size}");
                Assert.AreEqual(0, coverage[size * size - 1], $"bottom-right corner clear at {size}");
            }

            // Small levels keep the minimum stroke width, so the line does not thin out to grey.
            double inked16 = PenHideButtonLayout.RasterizeClosedEye(16).Sum();
            double inked128 = PenHideButtonLayout.RasterizeClosedEye(128).Sum() / 64;
            Assert.IsTrue(inked16 > inked128, "the 16 px eye has relatively more ink than a scaled-down 128 px eye");
        }

        [TestMethod]
        public void SomeEyesAreCatsAndGoatsAndStaySo()
        {
            var counts = Enumerable.Range(1, 10000).GroupBy(id => PenHideButtonLayout.PupilOf(id)).ToDictionary(g => g.Key, g => g.Count());
            foreach (var kind in new[] { PenHideButtonLayout.PupilKind.CatSlit, PenHideButtonLayout.PupilKind.GoatBar })
                Assert.AreEqual(10000.0 / PenHideButtonLayout.AnimalEyeOneIn, counts[kind], 300, $"{kind} about 1 in {PenHideButtonLayout.AnimalEyeOneIn}");

            Assert.AreEqual(PenHideButtonLayout.PupilOf(12345), PenHideButtonLayout.PupilOf(12345), "a location keeps its eye");
        }

        [TestMethod]
        public void CatSlitIsTallAndGoatBarIsWide()
        {
            var cat = PenHideButtonLayout.Cat;
            var goat = PenHideButtonLayout.Goat;
            Assert.IsTrue(cat.PupilHalfHeight > 5 * cat.PupilHalfWidth);
            Assert.IsTrue(goat.PupilHalfWidth > 2.5 * goat.PupilHalfHeight);
            Assert.IsTrue(cat.IrisRadius > PenHideButtonLayout.IrisRadius, "cats and goats show little white");

            foreach (var eye in new[] { cat, goat })
            {
                // The pupil is clear: no iris triangle has its centre inside it.
                foreach (Vector2[] t in PenHideButtonLayout.IrisTriangles(1, eye, 200))
                {
                    double x = (t[0].X + t[1].X + t[2].X) / 3 - eye.IrisCenter.X;
                    double y = (t[0].Y + t[1].Y + t[2].Y) / 3 - eye.IrisCenter.Y;
                    Assert.IsFalse(Math.Abs(y) < eye.PupilHalfHeightAt(x) - 0.02, "the pupil is clear (within the straight chords between columns)");
                }
            }
        }

        [TestMethod]
        public void IrisIsCroppedByTheLidsNotRedrawn()
        {
            Assert.AreEqual(0, PenHideButtonLayout.IrisTriangles(0).Count, "closed: no iris");

            double ring = Math.PI * (PenHideButtonLayout.IrisRadius * PenHideButtonLayout.IrisRadius - PenHideButtonLayout.PupilRadius * PenHideButtonLayout.PupilRadius);
            double open = PenHideButtonLayout.IrisTriangles(1, 400).Sum(TriangleArea);
            Assert.AreEqual(ring, open, ring * 0.02, "open: the whole ring");

            // The visible area only grows as the lid rises: the same circle, uncovered, never a new one.
            double previous = 0;
            foreach (double o in new[] { 0.1, 0.3, 0.5, 0.7, 0.9, 1.0 })
            {
                double area = PenHideButtonLayout.IrisTriangles(o, 400).Sum(TriangleArea);
                Assert.IsTrue(area >= previous - 1e-9, $"area at {o}");
                previous = area;
            }

            foreach (Vector2[] t in PenHideButtonLayout.IrisTriangles(1, 400))
            {
                Vector2 c = new((t[0].X + t[1].X + t[2].X) / 3, (t[0].Y + t[1].Y + t[2].Y) / 3);
                Assert.IsFalse(Vector2.Distance(c, PenHideButtonLayout.IrisCenter) < PenHideButtonLayout.PupilRadius - 1e-6, "the pupil is clear");
            }
        }

        [TestMethod]
        public void LeavingPlaysTheOpeningBackwardsFromWhereItIs()
        {
            Assert.AreEqual(TimeSpan.FromMilliseconds(500), PenHideButtonLayout.ReverseCloseTime(1));
            Assert.AreEqual(TimeSpan.FromMilliseconds(125), PenHideButtonLayout.ReverseCloseTime(0.25));
            Assert.AreEqual(TimeSpan.Zero, PenHideButtonLayout.ReverseCloseTime(0));
        }

        [TestMethod]
        public void SettingDefaultsTo500AndRoundsTo100MsSteps()
        {
            Assert.AreEqual(500, AnnotationSettings.DEFAULT_HIDE_FADE_OUT_MS);
            PropertyInfo setting = typeof(WebAnnotation.Properties.Settings).GetProperty(nameof(AnnotationSettings.HideFadeOutMs))!;
            Assert.AreEqual("500", setting.GetCustomAttribute<System.Configuration.DefaultSettingValueAttribute>()!.Value);

            var vm = new AnnotationPreferencesDialogViewModel { HideFadeOutMs = 1260 };
            Assert.AreEqual(1000, vm.HideFadeOutMs);
            vm.HideFadeOutMs = 240;
            Assert.AreEqual(200, vm.HideFadeOutMs);
            vm.ResetToDefaults();
            Assert.AreEqual(500, vm.HideFadeOutMs);
        }
    }
}
