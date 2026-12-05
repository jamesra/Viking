using System;
using System.Collections.Generic;
using System.Linq;
using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.AnnotationServiceTypes;
using WebAnnotation;
using WebAnnotation.UI;

namespace WebAnnotationTests
{
    /// <summary>
    /// The open-eye button at the top left: shown while anything on the section is hidden, fading out as the last one
    /// fades in, clickable only before that fade starts, and bringing back everything hidden on the section.
    /// </summary>
    [TestClass]
    public class RevealHiddenButtonTests
    {
        [TestMethod]
        public void NothingHiddenMeansNoButton()
        {
            Assert.AreEqual(0f, RevealHiddenButtonLayout.Opacity([]));
        }

        [TestMethod]
        public void FullyShownWhileAnyLocationIsStillHidden()
        {
            float opacity = RevealHiddenButtonLayout.Opacity([0.7f, 0f]);
            Assert.AreEqual(1f, opacity);
            Assert.IsTrue(RevealHiddenButtonLayout.IsClickable(opacity));
        }

        [TestMethod]
        public void FadesWithTheLastHiddenLocationAndIsNotClickable()
        {
            float opacity = RevealHiddenButtonLayout.Opacity([0.9f, 0.3f]);
            Assert.AreEqual(0.7f, opacity, 1e-6);
            Assert.IsFalse(RevealHiddenButtonLayout.IsClickable(opacity));
        }

        /// <summary>
        /// The button asks the store for every hidden key in scope, so a hidden auto-segmentation ring shows it as a hidden
        /// location does (user, 2026-12-04: hiding a proposal with its eye showed no open eye).
        /// </summary>
        [TestMethod]
        public void AHiddenRingAloneShowsTheButtonAndIsBroughtBack()
        {
            DateTime now = new(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
            TemporarilyHiddenAnnotations hidden = new(() => now);
            hidden.Hide(new TemporarilyHiddenAnnotations.RingKey(5), TimeSpan.FromSeconds(60));
            hidden.Hide(new TemporarilyHiddenAnnotations.RingKey(8), TimeSpan.FromSeconds(60));

            HashSet<long> section = [5];
            Func<object, bool> scope = key => TemporarilyHiddenAnnotations.KeyTouches(key, section);
            CollectionAssert.AreEqual(new[] { 0f }, hidden.FadeIns(scope), "only the ring seeded on this section");
            Assert.AreEqual(1f, RevealHiddenButtonLayout.Opacity(hidden.FadeIns(scope)));

            Assert.AreEqual(1, hidden.RestoreAll(scope));
            now += TimeSpan.FromSeconds(10);
            Assert.AreEqual(0f, RevealHiddenButtonLayout.Opacity(hidden.FadeIns(scope)), "gone once the ring is back");
            Assert.IsTrue(hidden.IsHidden(new TemporarilyHiddenAnnotations.RingKey(8)), "another section's ring stays hidden");
        }

        [TestMethod]
        public void RestoreAllStartsTheMatchingKeysFadingIn()
        {
            DateTime now = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
            TemporarilyHiddenAnnotations hidden = new(() => now);
            hidden.Hide(1L, TimeSpan.FromSeconds(60));
            hidden.Hide(2L, TimeSpan.FromSeconds(60));
            hidden.Hide(new LocationLinkKey(1, 9), TimeSpan.FromSeconds(60));

            HashSet<long> section = [1];
            Assert.AreEqual(2, hidden.RestoreAll(key => TemporarilyHiddenAnnotations.KeyTouches(key, section)));

            now += TimeSpan.FromSeconds(10);
            Assert.IsFalse(hidden.IsHidden(1L), "back after the fade");
            Assert.IsTrue(hidden.IsHidden(2L), "another section's location stays hidden");
        }

        [TestMethod]
        public void KeyTouchesLocationsRingsAndLinkEnds()
        {
            HashSet<long> ids = [5];
            Assert.IsTrue(TemporarilyHiddenAnnotations.KeyTouches(5L, ids));
            Assert.IsFalse(TemporarilyHiddenAnnotations.KeyTouches(6L, ids));
            Assert.IsTrue(TemporarilyHiddenAnnotations.KeyTouches(new TemporarilyHiddenAnnotations.RingKey(5), ids));
            Assert.IsTrue(TemporarilyHiddenAnnotations.KeyTouches(new LocationLinkKey(7, 5), ids));
            Assert.IsFalse(TemporarilyHiddenAnnotations.KeyTouches(new LocationLinkKey(7, 8), ids));
        }

        [TestMethod]
        public void GlyphIsTwoLidsInsideTheDisc()
        {
            Vector2[][] strokes = RevealHiddenButtonLayout.Glyph();
            Assert.AreEqual(2, strokes.Length);
            Assert.IsTrue(strokes.SelectMany(s => s).All(p => p.X * p.X + p.Y * p.Y < 1));
        }
    }
}
