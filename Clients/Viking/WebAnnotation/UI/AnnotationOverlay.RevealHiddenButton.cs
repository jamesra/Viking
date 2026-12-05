using System;
using System.Collections.Generic;
using System.Linq;
using Geometry;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Viking.Common;
using Viking.UI;
using VikingXNAGraphics;
using WebAnnotation.UI.Commands;
using WebAnnotation.UI;
using WebAnnotation.ViewModel;
using WebAnnotation.View;
using GeometryVector2 = Geometry.Vector2;

namespace WebAnnotation
{
    /// <summary>
    /// The open-eye button in the viewer's top left corner, the counterpart of the closed eyes: shown while the
    /// default command runs and anything on the section is hidden (Del or a closed eye): a location, an auto-segmentation
    /// ring, a link (<c>AnnotationOverlay.RevealScope</c>). Clicking it brings back everything in that scope. It fades out as
    /// the last hidden one fades back in, at the same rate, and takes no click once it has started to fade.
    /// </summary>
    internal static class RevealHiddenButtonLayout
    {
        /// <summary>The button's radius in screen pixels: the size of the pen choice buttons.</summary>
        internal const double RadiusPixels = ActionSelectionCanvasControl.ButtonScreenPixels / 2;

        /// <summary>Gap between the button and the viewer's top and left edges, in screen pixels.</summary>
        internal const double MarginPixels = ActionSelectionCanvasControl.EdgeMarginPixels;

        internal static GeometryVector2 ScreenCenter => new(MarginPixels + RadiusPixels, MarginPixels + RadiusPixels);

        /// <summary>
        /// The button's opacity: 1 minus how far the least faded-in hidden location has come back, so the button fades out
        /// as the last one fades in; 0 when nothing is hidden. <paramref name="fadeIns"/> are the hidden locations' fades
        /// (0 hidden, 1 fully back).
        /// </summary>
        internal static float Opacity(IEnumerable<float> fadeIns)
        {
            float least = 1f;
            foreach (float fade in fadeIns)
                least = Math.Min(least, fade);

            return 1f - least;
        }

        /// <summary>Clickable only at full opacity: once the last hidden location starts fading in, the button is leaving.</summary>
        internal static bool IsClickable(float opacity) => opacity >= 1f;

        /// <summary>
        /// The strokes of an open eye, as offsets from the centre in units of the radius (x right, y down): the upper and
        /// lower lids meeting at the corners. The pupil is drawn as a filled disc of <see cref="PupilRadius"/>.
        /// </summary>
        internal static GeometryVector2[][] Glyph()
        {
            const int arcPoints = 11;
            GeometryVector2 Lid(double t, double sign) => new(0.65 * t, sign * 0.38 * (1 - t * t));
            GeometryVector2[] Arc(double sign) => [.. Enumerable.Range(0, arcPoints).Select(i => Lid(-1 + 2.0 * i / (arcPoints - 1), sign))];
            return [Arc(-1), Arc(1)];
        }

        /// <summary>The pupil's radius in units of the button's radius.</summary>
        internal const double PupilRadius = 0.2;
    }

    internal partial class AnnotationOverlay
    {
        /// <summary>Help for the open eye, listed beside its press handler (<see cref="RevealHiddenButtonAt"/>).</summary>
        internal static readonly HelpEntry[] RevealHiddenButtonHelp =
        [
            new("Bring back every hidden annotation on the section", HelpModifiers.None,
                [HelpInput.LeftClick, HelpInput.PenContact], "on the open eye at the top left"),
        ];

        /// <summary>The open eye's opacity from the last frame (<see cref="RevealHiddenButtonLayout.Opacity"/>).</summary>
        private float revealHiddenButtonOpacity;

        /// <summary>
        /// The open eye's key in the shared button layer: its hover and press come from
        /// <see cref="CanvasButtonLayer.StateOf"/>, which tracks the mouse and a hovering pen for every button.
        /// </summary>
        private readonly object revealHiddenButtonKey = new();

        /// <summary>True while the open eye can show at all: annotations shown and the default command, in or out of pen mode.</summary>
        private bool RevealHiddenButtonAllowed =>
            _Parent is not null && _Parent.ShowOverlays && IsCommandDefault();

        /// <summary>The adjacent sections' locations in view last frame, before hidden ones were dropped.</summary>
        private HashSet<long> revealAdjacentLocationIds = [];

        /// <summary>
        /// The one scope of the open eye, for showing it and for what it brings back: every hidden key, of any kind
        /// (<see cref="TemporarilyHiddenAnnotations.KeyOf"/>: a location, an auto-segmentation ring, a link), that touches a
        /// location of the current section or an adjacent section's location in view (<see cref="TemporarilyHiddenAnnotations.KeyTouches"/>).
        /// Asking the store for hidden keys, rather than the views drawn for their fades, covers whatever can be hidden
        /// (user, 2026-12-04: a hidden proposal did not show the eye).
        /// </summary>
        private Func<object, bool> RevealScope()
        {
            HashSet<long> ids = [.. revealAdjacentLocationIds];
            if (GetAnnotationsForSection(CurrentSectionNumber) is SectionAnnotationsView section)
                ids.UnionWith(section.GetLocations().Select(view => view.ID));

            return key => TemporarilyHiddenAnnotations.KeyTouches(key, ids);
        }

        /// <summary>
        /// Works out the open eye's opacity from every hidden key in its scope (<see cref="RevealScope"/>);
        /// <paramref name="adjacentInView"/> are the adjacent sections' locations in view, before hidden ones are dropped.
        /// </summary>
        private void UpdateRevealHiddenButton(IEnumerable<LocationCanvasView> adjacentInView)
        {
            revealAdjacentLocationIds = [.. adjacentInView.Select(view => view.ID)];
            revealHiddenButtonOpacity = RevealHiddenButtonAllowed && !hiddenAnnotations.IsEmpty
                ? RevealHiddenButtonLayout.Opacity(hiddenAnnotations.FadeIns(RevealScope()).Where(fade => fade < 1f))
                : 0f;
        }

        /// <summary>
        /// The open eye at a screen point, or null. A left click or pen tap brings back every location hidden on the current
        /// section, the rings they seed and the links that touch them, fading in as Insert does.
        /// </summary>
        private CanvasButton? RevealHiddenButtonAt(int x, int y)
        {
            if (!RevealHiddenButtonAllowed || !RevealHiddenButtonLayout.IsClickable(revealHiddenButtonOpacity) ||
                !PenHideButtonLayout.Contains(RevealHiddenButtonLayout.ScreenCenter, RevealHiddenButtonLayout.RadiusPixels, x, y))
                return null;

            return new CanvasButton(press =>
            {
                if (press.IsPrimary)
                    RevealHiddenOnSection();
            }, owner: this)
            { HoverKey = revealHiddenButtonKey };
        }

        /// <summary>Starts everything hidden in the open eye's scope (<see cref="RevealScope"/>) fading back in.</summary>
        private void RevealHiddenOnSection()
        {
            int restored = hiddenAnnotations.RestoreAll(RevealScope());
            System.Diagnostics.Trace.WriteLine($"Open eye restored {restored} hidden annotations on section {CurrentSectionNumber}");
            ScheduleHiddenAnnotationRedraw();
            InvalidateParent();
        }

        /// <summary>Draws the open eye in the top left corner, dark strokes over transparency like the closed eyes, at the opacity worked out this frame.</summary>
        private void DrawRevealHiddenButton(GraphicsDevice graphicsDevice, VikingXNA.Scene scene)
        {
            float opacity = revealHiddenButtonOpacity;
            if (opacity <= 0f)
                return;

            // Its own look for hover and press (it has no disc for PenButtonStyle.DrawEffects): the strokes darken.
            bool hover = _Parent.ButtonLayer.StateOf(revealHiddenButtonKey) != CanvasButtonVisualState.Normal &&
                         RevealHiddenButtonLayout.IsClickable(opacity);
            GeometryVector2 center = RevealHiddenButtonLayout.ScreenCenter;
            double radius = RevealHiddenButtonLayout.RadiusPixels;
            double downsample = _Parent.Downsample;

            Circle disc = new(_Parent.ScreenToWorld(center.X, center.Y), radius * downsample);
            CircleView ring = PenButtonStyle.RingFor(disc, EyeColor);
            ring.Alpha = (hover ? 1.0f : 0.5f) * opacity;
            CircleView pupil = new(new Circle(disc.Center, radius * RevealHiddenButtonLayout.PupilRadius * downsample), EyeColor)
            {
                Alpha = (hover ? 1.0f : 0.6f) * opacity,
            };
            CircleView.Draw(graphicsDevice, scene, OverlayStyle.Alpha,
                [ring, pupil]);

            double lineWidth = Math.Max(1.5, radius * 0.12) * downsample;
            PolyLineView[] lids = [.. RevealHiddenButtonLayout.Glyph().Select(stroke => new PolyLineView(
                stroke.Select(o => _Parent.ScreenToWorld(center.X + o.X * radius, center.Y + o.Y * radius)),
                EyeColor, null, lineWidth, LineStyle.NoBlur)
            { Alpha = (hover ? 1.0f : 0.6f) * opacity, ShowControlPoints = false })];
            PolyLineView.Draw(graphicsDevice, scene, OverlayStyle.Alpha, HaloFor(lids, downsample));
            PolyLineView.Draw(graphicsDevice, scene, OverlayStyle.Alpha, lids);

            // Keep drawing while it fades out with the last hidden location.
            if (!RevealHiddenButtonLayout.IsClickable(opacity))
                VikingXNAGraphics.FrameRequests.Request("open eye fade");
        }
    }
}
