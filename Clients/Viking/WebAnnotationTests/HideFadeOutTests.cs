using System;
using System.Collections.Generic;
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

        /// <summary>A hovered eye waits 1.5 s before it opens, and keeps running (asking for frames) while it waits (user, 2026-12-10).</summary>
        [TestMethod]
        public void TweenWaitsOutItsDelayBeforeMoving()
        {
            DateTime now = T0;
            IconTween tween = new(0, () => now);
            tween.AnimateTo(1, PenHideButtonLayout.HoverOpenTime, PenHideButtonLayout.HoverOpenDelay);
            now = T0.AddMilliseconds(1499);
            Assert.AreEqual(0, tween.Value, 1e-9, "still closed during the delay");
            Assert.IsTrue(tween.IsRunning, "waiting counts as running, so frames keep coming");
            now = T0 + PenHideButtonLayout.HoverOpenDelay + PenHideButtonLayout.HoverOpenTime;
            Assert.AreEqual(1, tween.Value, 1e-9);
        }

        /// <summary>The gaze clock: zero until fully open, counting while open, frozen while the eye closes.</summary>
        [TestMethod]
        public void TimeHeldOpenCountsFromFullyOpenAndFreezesOnClose()
        {
            DateTime now = T0;
            IconTween tween = new(0, () => now);
            tween.AnimateTo(1, TimeSpan.FromMilliseconds(400), TimeSpan.FromMilliseconds(1500));
            now = T0.AddMilliseconds(1800);
            Assert.AreEqual(TimeSpan.Zero, tween.TimeHeldAt(1), "still opening");
            now = T0.AddMilliseconds(2900);
            Assert.AreEqual(TimeSpan.FromMilliseconds(1000), tween.TimeHeldAt(1));
            tween.AnimateTo(0, TimeSpan.FromMilliseconds(400));
            now = T0.AddMilliseconds(3100);
            Assert.AreEqual(TimeSpan.FromMilliseconds(1000), tween.TimeHeldAt(1), "a closing eye keeps its glance");

            // Leaving during the delay, before it ever opened, holds nothing.
            tween.AnimateTo(1, TimeSpan.FromMilliseconds(400), TimeSpan.FromMilliseconds(1500));
            now = T0.AddMilliseconds(3200);
            tween.AnimateTo(0, TimeSpan.Zero);
            Assert.AreEqual(TimeSpan.Zero, tween.TimeHeldAt(1));
        }

        /// <summary>An open eye looks straight ahead for its first second, then its first glance leaves from the centre.</summary>
        [TestMethod]
        public void GazeStartsStraightAheadAfterTheEyeHasBeenOpenASecond()
        {
            for (long key = 1; key <= 500; key++)
            {
                Assert.AreEqual(new Vector2(0, 0), PenHideButtonLayout.GazeOffset(key, PenHideButtonLayout.GazeSeconds(TimeSpan.Zero)));
                Assert.AreEqual(new Vector2(0, 0), PenHideButtonLayout.GazeOffset(key, PenHideButtonLayout.GazeSeconds(TimeSpan.FromMilliseconds(999))));
                Assert.AreEqual(new Vector2(0, 0), PenHideButtonLayout.GazeOffset(key, 0), "before fixation 0 starts");
            }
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
            Assert.AreEqual(6, PenHideButtonLayout.Glyph(0.3).Length, "a person's opening eye keeps shrinking lashes");
            Assert.AreEqual(2, PenHideButtonLayout.Glyph(0.3, lashes: false).Length, "an animal's opening eye has none");
            Assert.AreEqual(5, PenHideButtonLayout.Glyph(0, lashes: false).Length, "every closed eye has lashes");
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
        public void GazeStaysInReachIsRepeatableAndHoldsBetweenGlances()
        {
            Random random = new(7);
            for (int i = 0; i < 10000; i++)
            {
                long key = random.Next();
                double seconds = random.NextDouble() * 1000;
                Vector2 gaze = PenHideButtonLayout.GazeOffset(key, seconds);
                Assert.IsTrue(PenHideButtonLayout.InGazeReach(gaze), $"key {key} at {seconds} s looks out of reach: {gaze}");
                Assert.AreEqual(gaze, PenHideButtonLayout.GazeOffset(key, seconds), "the same key and time give the same gaze");
            }

            // Mostly still: over 20 s, the gaze moves in only a few short glances.
            int moving = 0;
            Vector2 previous = PenHideButtonLayout.GazeOffset(42, 0);
            for (int ms = 1; ms <= 20000; ms++)
            {
                Vector2 now = PenHideButtonLayout.GazeOffset(42, ms / 1000.0);
                if (now != previous)
                    moving++;
                previous = now;
            }

            Assert.IsTrue(moving <= 20 * PenHideButtonLayout.SaccadeSeconds * 1000 + 20, $"moved during {moving} ms of 20 s");
            Assert.IsTrue(moving > 0, "it glances");
        }

        [TestMethod]
        public void GlancesAreMostlyShortStepsAndLookDownMoreThanUp()
        {
            // One sample in the middle of each fixation (fixation k holds from at most k + 0.5 until k + 1).
            List<double> moves = [];
            int down = 0, up = 0;
            for (long key = 1; key <= 50; key++)
            {
                Vector2 previous = PenHideButtonLayout.GazeOffset(key, 0.75);
                for (int k = 1; k < 200; k++)
                {
                    Vector2 now = PenHideButtonLayout.GazeOffset(key, k + 0.75);
                    if (now != previous)
                        moves.Add(Math.Sqrt((now.X - previous.X) * (now.X - previous.X) + (now.Y - previous.Y) * (now.Y - previous.Y)));
                    if (now.Y > 0.02) down++;
                    else if (now.Y < -0.02) up++;
                    previous = now;
                }
            }

            moves.Sort();
            double median = moves[moves.Count / 2];
            Assert.IsTrue(median <= PenHideButtonLayout.GazeStep, $"median glance {median:F3} should be a short step");
            Assert.IsTrue(moves[moves.Count - 1] > PenHideButtonLayout.GazeStep, "an occasional big jump");
            Assert.IsTrue(down > 1.3 * up, $"looks down ({down}) more than up ({up})");
        }

        [TestMethod]
        public void PupilKindsFollowTheRarityTableAndALocationKeepsItsEye()
        {
            Assert.AreEqual(100, PenHideButtonLayout.PupilRarity.Sum(r => r.Percent), "the rarities sum to 100%");
            CollectionAssert.AreEquivalent(PenHideButtonLayout.PupilKinds, PenHideButtonLayout.PupilRarity.Select(r => r.Kind).ToArray(), "every kind once");

            const int n = 20000;
            var counts = Enumerable.Range(1, n).GroupBy(id => PenHideButtonLayout.PupilOf(id)).ToDictionary(g => g.Key, g => g.Count());
            foreach ((var kind, int percent) in PenHideButtonLayout.PupilRarity)
                Assert.AreEqual(n * percent / 100.0, counts[kind], n * 0.01, $"{kind} appears about {percent}% of the time");

            Assert.AreEqual(PenHideButtonLayout.PupilOf(12345), PenHideButtonLayout.PupilOf(12345), "a location keeps its eye");
        }

        /// <summary>A pupil in <see cref="PenHideButtonLayout.AnimalIrisRadius"/> units, whatever the iris's size.</summary>
        private static Func<double, double, bool> Shape(PenHideButtonLayout.EyeAnatomy eye)
        {
            double scale = PenHideButtonLayout.AnimalIrisRadius / eye.IrisRadius;
            return (u, v) => eye.InPupil(u * scale, v * scale);
        }

        [TestMethod]
        public void NonMammalIrisFillsTheOpening()
        {
            foreach (var eye in new[] { PenHideButtonLayout.Cuttlefish, PenHideButtonLayout.Skate, PenHideButtonLayout.Gecko, PenHideButtonLayout.Frog })
            {
                foreach (var corner in new[] { new Vector2(-0.65, -0.05), new Vector2(0.65, -0.05), new Vector2(0, -0.45), new Vector2(0, 0.25) })
                    Assert.IsTrue(Vector2.Distance(corner, eye.IrisCenter) <= eye.IrisRadius, $"iris reaches {corner}");
            }

            Assert.IsTrue(PenHideButtonLayout.Goat.IrisRadius < PenHideButtonLayout.OpeningIrisRadius, "mammals keep white corners");
        }

        [TestMethod]
        public void PupilShapesHaveTheirAnimalsProportions()
        {
            var cat = PenHideButtonLayout.Cat.InPupil;
            var goat = PenHideButtonLayout.Goat.InPupil;
            Assert.IsTrue(cat(0, 0.7) && !cat(0.2, 0), "cat: tall and narrow");
            var midLight = PenHideButtonLayout.CatMidLight.InPupil;
            Assert.IsTrue(midLight(0.25, 0) && !midLight(0, 0.7) && midLight(0, 0.55), "mid-light cat: wider and shorter than the slit");
            Assert.IsFalse(midLight(0.12, 0.55), "pointed ends, not rounded");
            Assert.IsTrue(goat(0.6, 0) && !goat(0, 0.35), "goat: wide and low");
            var skate = Shape(PenHideButtonLayout.Skate);
            Assert.IsTrue(skate(0, 0.45) && !skate(0, 0), "skate: the operculum covers the middle, the crescent is below");
            var gecko = Shape(PenHideButtonLayout.Gecko);
            Assert.IsTrue(gecko(0, 0.5) && !gecko(0, 0.33), "gecko: pinholes with iris between");
            var w = Shape(PenHideButtonLayout.Cuttlefish);
            Assert.IsTrue(w(0, -0.2) && w(0.4, 0.3) && !w(0.4, -0.2), "cuttlefish: up in the middle, down on each side");
            var heart = Shape(PenHideButtonLayout.Frog);
            Assert.IsTrue(heart(0.25, -0.3) && !heart(0, -0.52) && heart(0, 0.4), "heart: two lobes on top, point at the bottom");
            Assert.IsTrue(PenHideButtonLayout.Cat.IrisRadius > PenHideButtonLayout.IrisRadius, "animals show little white");
        }

        private static bool InTriangle(Vector2 p, Vector2[] t)
        {
            double Cross(Vector2 a, Vector2 b, Vector2 c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
            double d1 = Cross(t[0], t[1], p), d2 = Cross(t[1], t[2], p), d3 = Cross(t[2], t[0], p);
            bool negative = d1 < 0 || d2 < 0 || d3 < 0, positive = d1 > 0 || d2 > 0 || d3 > 0;
            return !(negative && positive);
        }

        [TestMethod]
        public void ThirdEyelidSweepsAheadOfTheLidAndRetractsAfterIt()
        {
            Assert.AreEqual(0, PenHideButtonLayout.MembraneTriangles(1).Count, "open: tucked away");
            Assert.AreEqual(0, PenHideButtonLayout.MembraneTriangles(0).Count, "closed: nothing shows");
            Assert.AreEqual(1, PenHideButtonLayout.MembraneCover(0.6), 1e-9, "covering while the lid is still 60% open");

            double Area(double o) => PenHideButtonLayout.MembraneTriangles(o, 200).Sum(TriangleArea);
            double partial = Area(0.85), full = Area(0.6);
            Assert.IsTrue(partial > 0 && partial < full, "part way across, then over the whole opening");

            // It enters from the inner corner (left).
            double meanX = PenHideButtonLayout.MembraneTriangles(0.9, 200).SelectMany(t => t).Average(p => p.X);
            Assert.IsTrue(meanX < 0, "the sheet comes from the left");

            Assert.IsTrue(PenHideButtonLayout.Cat.ThirdEyelid && PenHideButtonLayout.Goat.ThirdEyelid && PenHideButtonLayout.Frog.ThirdEyelid);
            Assert.IsFalse(PenHideButtonLayout.Human.ThirdEyelid || PenHideButtonLayout.Gecko.ThirdEyelid || PenHideButtonLayout.Skate.ThirdEyelid);
            Assert.IsTrue(PenHideButtonLayout.Human.Lashes && PenHideButtonLayout.Cat.Lashes && PenHideButtonLayout.Goat.Lashes, "mammals have lashes");
            Assert.IsFalse(PenHideButtonLayout.Frog.Lashes || PenHideButtonLayout.Gecko.Lashes || PenHideButtonLayout.Skate.Lashes || PenHideButtonLayout.Cuttlefish.Lashes);
        }

        [TestMethod]
        public void IrisColoursComeFromTheSpeciesAndStayWithTheLocation()
        {
            foreach (var kind in PenHideButtonLayout.PupilKinds)
            {
                var eye = PenHideButtonLayout.AnatomyOf(kind);
                var seen = Enumerable.Range(1, 500).Select(id => PenHideButtonLayout.IrisColorOf(id, eye)).Distinct().ToList();
                Assert.IsTrue(seen.All(c => eye.IrisColors.Contains(c)), $"{kind}: only its own colours");
                Assert.AreEqual(eye.IrisColors.Distinct().Count(), seen.Count, $"{kind}: every colour turns up");
            }

            Assert.AreEqual(PenHideButtonLayout.IrisColorOf(777, PenHideButtonLayout.Cat), PenHideButtonLayout.IrisColorOf(777, PenHideButtonLayout.Cat));
        }

        [TestMethod]
        public void HaloIsWiderThanTheStroke()
        {
            double stroke = PenHideButtonLayout.RasterizeClosedEye(64).Sum();
            double halo = PenHideButtonLayout.RasterizeClosedEye(64, 1).Sum();
            Assert.IsTrue(halo > stroke * 1.3, "a pixel more on each side");
        }

        [TestMethod]
        public void PupilIsFilledWhereTheIrisLeavesAGapAndTheScleraFillsTheOpening()
        {
            foreach (var kind in PenHideButtonLayout.PupilKinds)
            {
                var eye = PenHideButtonLayout.AnatomyOf(kind);
                List<Vector2[]> pupil = PenHideButtonLayout.PupilTriangles(1, eye, 160);
                Assert.IsTrue(pupil.Sum(TriangleArea) > 0, $"{kind}: a pupil is drawn");
                int outside = pupil.Count(t => TriangleArea(t) > 1e-6 &&
                    !eye.IsPupil((t[0].X + t[1].X + t[2].X) / 3, (t[0].Y + t[1].Y + t[2].Y) / 3));
                Assert.IsTrue(outside <= pupil.Count / 20, $"{kind}: the pupil fill stays in the pupil ({outside} of {pupil.Count} off its edge)");

                // Iris and pupil together cover the visible disc with no overlap (the whole opening, up to sampling, for non-mammals).
                double together = PenHideButtonLayout.IrisTriangles(1, eye, 160).Sum(TriangleArea) + pupil.Sum(TriangleArea);
                double sclera = PenHideButtonLayout.ScleraTriangles(1, 160).Sum(TriangleArea);
                Assert.IsTrue(together <= sclera * 1.01 + 1e-6, $"{kind}: iris and pupil fit inside the opening");
            }

            Assert.IsTrue(PenHideButtonLayout.Human.WhiteSclera && PenHideButtonLayout.Cat.WhiteSclera && PenHideButtonLayout.CatMidLight.WhiteSclera && PenHideButtonLayout.Goat.WhiteSclera, "mammals: white");
            Assert.IsFalse(PenHideButtonLayout.Cuttlefish.WhiteSclera || PenHideButtonLayout.Skate.WhiteSclera || PenHideButtonLayout.Gecko.WhiteSclera || PenHideButtonLayout.Frog.WhiteSclera, "no white outside mammals");
            Assert.AreEqual(0, PenHideButtonLayout.ScleraTriangles(0).Count, "closed: no sclera");
        }

        [TestMethod]
        public void EveryOpenEyeShowsIrisAroundAClearPupil()
        {
            foreach (var kind in PenHideButtonLayout.PupilKinds)
            {
                var eye = PenHideButtonLayout.AnatomyOf(kind);
                List<Vector2[]> triangles = PenHideButtonLayout.IrisTriangles(1, eye, 160);
                int pupilSeen = 0, irisSeen = 0;
                const double margin = 0.012;
                for (double x = -0.6; x <= 0.6; x += 0.025)
                {
                    for (double y = -0.5; y <= 0.3; y += 0.025)
                    {
                        Vector2 p = new(x, y);
                        double r = Vector2.Distance(p, eye.IrisCenter);
                        if (r > eye.IrisRadius - margin)
                            continue;

                        // Skip points near a pupil edge, and those the lids may cover (judged by the mesh's own extent).
                        bool pupil = eye.IsPupil(x, y);
                        if (new[] { (margin, 0.0), (-margin, 0.0), (0.0, margin), (0.0, -margin) }.Any(d => eye.IsPupil(x + d.Item1, y + d.Item2) != pupil))
                            continue;

                        bool covered = triangles.Any(t => InTriangle(p, t));
                        if (pupil)
                        {
                            Assert.IsFalse(covered, $"{kind}: the pupil is clear at ({x:F3}, {y:F3})");
                            pupilSeen++;
                        }
                        else if (covered)
                        {
                            irisSeen++;
                        }
                    }
                }

                Assert.IsTrue(pupilSeen > 0 && irisSeen > 0, $"{kind}: both pupil and iris show");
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
            Assert.AreEqual(TimeSpan.FromMilliseconds(400), PenHideButtonLayout.ReverseCloseTime(1));
            Assert.AreEqual(TimeSpan.FromMilliseconds(100), PenHideButtonLayout.ReverseCloseTime(0.25));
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
