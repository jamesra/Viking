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
            Assert.AreEqual(0, PenHideButtonLayout.PupilRadius(0));
            Assert.IsTrue(PenHideButtonLayout.PupilRadius(1) > 0);
            foreach (double o in new[] { 0, 0.3, 0.7, 1 })
                Assert.IsTrue(PenHideButtonLayout.Glyph(o).SelectMany(s => s).All(p => p.X * p.X + p.Y * p.Y < 1), $"inside the ring at {o}");
        }

        [TestMethod]
        public void LowerLidStaysFixedAndTheIrisSitsInTheOpening()
        {
            Vector2[] lowerClosed = PenHideButtonLayout.Glyph(0)[0];
            foreach (double o in new[] { 0.3, 0.6, 1 })
                CollectionAssert.AreEqual(lowerClosed, PenHideButtonLayout.Glyph(o)[0], $"lower lid at {o}");

            Assert.IsNull(PenHideButtonLayout.Iris(0));
            var iris = PenHideButtonLayout.Iris(1)!.Value;
            Vector2 upperMiddle = PenHideButtonLayout.Glyph(1)[1][5];
            Vector2 lowerMiddle = lowerClosed[5];
            Assert.IsTrue(iris.Center.Y - iris.IrisRadius >= upperMiddle.Y - 1e-9 && iris.Center.Y + iris.IrisRadius <= lowerMiddle.Y + 1e-9, "between the lids");
            Assert.IsTrue(iris.PupilRadius < iris.IrisRadius);
        }

        [TestMethod]
        public void WhiteDiscLeavesTheOpeningClear()
        {
            double Area(Vector2[] t) => Math.Abs((t[1].X - t[0].X) * (t[2].Y - t[0].Y) - (t[2].X - t[0].X) * (t[1].Y - t[0].Y)) / 2;

            double closed = PenHideButtonLayout.WhiteTriangles(0, 200).Sum(Area);
            double open = PenHideButtonLayout.WhiteTriangles(1, 200).Sum(Area);
            Assert.AreEqual(Math.PI, closed, 0.01, "closed: the whole disc is white");
            Assert.IsTrue(open < closed - 0.3, "open: the sclera is cut out");

            var iris = PenHideButtonLayout.Iris(1)!.Value;
            foreach (Vector2[] t in PenHideButtonLayout.WhiteTriangles(1, 200))
            {
                Vector2 c = new((t[0].X + t[1].X + t[2].X) / 3, (t[0].Y + t[1].Y + t[2].Y) / 3);
                Assert.IsFalse(Vector2.Distance(c, iris.Center) < iris.PupilRadius, "nothing white over the pupil");
            }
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
