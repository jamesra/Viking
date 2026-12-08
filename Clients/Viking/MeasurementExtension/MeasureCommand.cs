using Geometry;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SIMeasurement;
using System.Windows.Forms;
using Viking.Common;
using VikingXNA;
using VikingXNAGraphics;

using Vector2 = Microsoft.Xna.Framework.Vector2;

namespace MeasurementExtension
{
    [Viking.Common.CommandAttribute()]
    public class MeasureCommand : Viking.UI.Commands.Command, Viking.Common.IHelp, Viking.Common.IObservableHelp
    {
        /// <summary>Shown after "Active command" in the help window.</summary>
        public override string Purpose => "Measure";

        Geometry.Vector2 Origin;
        private readonly LengthMeasurement PixelSize;

        /// <summary>The mouse actions and held modifiers <see cref="OnMouseDown"/> and <see cref="OnDraw"/> respond to.</summary>
        private static readonly HelpEntry[] MeasureHelp =
        [
            HelpEntry.For(HelpInput.LeftClick, "Start measuring from this point"),
            HelpEntry.For(HelpInput.RightClick, "Finish measuring"),
            new("Hold to measure a horizontal line", HelpModifiers.Shift),
            new("Hold to measure a vertical line", HelpModifiers.Ctrl),
        ];

        public virtual HelpEntry[] Help => [.. MeasureHelp, .. KeyHelp];

        public System.Collections.ObjectModel.ObservableCollection<HelpEntry> ObservableHelp => new(this.Help);

        public MeasureCommand(Viking.UI.Controls.SectionViewerControl parent, LengthMeasurement pixelSize)
            : base(parent)
        {
            //Make the cursor something distinct and appropriate for measuring
            parent.Cursor = Cursors.Cross;
            PixelSize = pixelSize;
        }

        protected override void OnMouseDown(object sender, System.Windows.Forms.MouseEventArgs e)
        {
            //            Geometry.Vector2 NewPosition = Parent.ScreenToWorld(e.X, e.Y);

            //Figure out if we are starting a rectangle
            if (e.Button == MouseButtons.Left)
            {
                Origin = Parent.ScreenToWorld(e.X, e.Y);
                this.CommandActive = true;
            }

            if (e.Button == MouseButtons.Right)
                this.Execute();

            base.OnMouseDown(sender, e);
        }

        protected override void OnMouseMove(object sender, MouseEventArgs e)
        {
            base.OnMouseMove(sender, e);

            Parent.Invalidate();
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="distance"></param>
        /// <returns>A string describing the distance in human readable units</returns>
        private static string DistanceToString(LengthMeasurement distance) =>
            Global.ScaleKnown
                ? LengthMeasurement.ConvertToReadableUnits(distance).ToString(3, PreserveNonSignificant: true)
                : $"{distance.Length:G3} px (no scale: use Set Scale)";

        /// <summary>
        /// 
        /// </summary>
        /// <param name="distance"></param>
        /// <returns>null if no value passed, otherwise as string describing the distance</returns>
        private string? DistanceToString(LengthMeasurement? distance)
        {
            if (distance.HasValue)
            {
                return DistanceToString(distance.Value);
            }

            return null;
        }

        private LengthMeasurement GetVolumeDistance(Geometry.Vector2 target)
        {
            return new LengthMeasurement(PixelSize.Units,
                Geometry.Vector2.Distance(Origin, target) * PixelSize.Length);
        }

        private LengthMeasurement? GetMosaicDistance(Geometry.Vector2 target)
        {
            if (false == Viking.UI.State.volume.UsingVolumeTransform)
            {
                return null;
            }

            bool transformedOrigin = Parent.Section.ActiveSectionToVolumeTransform.TryVolumeToSection(Origin, out Geometry.Vector2 mosaic_origin);
            bool transformedTarget = Parent.Section.ActiveSectionToVolumeTransform.TryVolumeToSection(target, out Geometry.Vector2 mosaic_target);

            if (transformedOrigin && transformedTarget)
            {
                return new LengthMeasurement(PixelSize.Units, Geometry.Vector2.Distance(mosaic_origin, mosaic_target) * PixelSize.Length);
            }

            return null;
        }

        public override void OnDraw(GraphicsDevice graphicsDevice, VikingXNA.Scene scene, BasicEffect basicEffect)
        {
            if (CommandActive == false)
                return;

            Color lineColor = Color.Yellow.SetAlpha(0.9f);//new Color(Color.YellowGreen.R, Color.YellowGreen.G, Color.YellowGreen.B, 0.75f));

            //Retrieve the mouse position from the last update, the base class records this for us
            Geometry.Vector2 target = MeasureAxisLock.Apply(Origin, this.oldWorldPosition,
                horizontal: Viking.UI.InputModifiers.Current == Keys.Shift,
                vertical: Viking.UI.InputModifiers.Current == Keys.Control);

            LengthMeasurement volumeDistance = GetVolumeDistance(target);
            var mosaicDistance = GetMosaicDistance(target);

            RoundLineCode.RoundLine lineToParent = new((float)Origin.X,
                                                   (float)Origin.Y,
                                                   (float)target.X,
                                                   (float)target.Y);

            Parent.LumaOverlayLineManager.Draw(lineToParent,
                                    (float)(6 * Parent.Downsample),
                                    lineColor.ConvertToHCL(),
                                    scene.Camera.View * scene.Projection,
                                    1,
                                    "Glow");

            //Draw the distance near the cursor
            string distanceLabelString = DistanceLabel(volumeDistance, mosaicDistance);
            Geometry.Vector2 DrawPosition = Parent.WorldToScreen(target.X, target.Y);
            var _alignment = FindTextAlignment(Origin, target);
            var anchor = FindTextAnchor(Origin, target);
            var fontSize = 40.0f;
            float fontScaleForVolume = (float)(fontSize / (double)VikingXNAGraphics.Global.DefaultFont.LineSpacing);
            //distanceLabel = new LabelView(distanceLabelString, target.ToVector2XY(),  lineColor, alignment,
            //anchor, scaleFontWithScene: false,  fontSize: 32);

            var label_size = VikingXNAGraphics.Global.DefaultFont.MeasureString(distanceLabelString) * fontScaleForVolume;
            var half_label_size = label_size / 2;
            Geometry.Vector2 offset = new(
                anchor.Horizontal == VikingXNAGraphics.HorizontalAlignment.LEFT ? 0 : anchor.Horizontal == VikingXNAGraphics.HorizontalAlignment.RIGHT ? -label_size.X : -half_label_size.X,
                anchor.Vertical == VikingXNAGraphics.VerticalAlignment.BOTTOM ? -label_size.Y : anchor.Vertical == VikingXNAGraphics.VerticalAlignment.TOP ? 0 : -half_label_size.Y
            );

            DrawPosition += offset;

            //Draw the distance near the cursor
            if (Parent.spriteBatch != null)
            {
                Parent.spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend);

                Parent.spriteBatch.DrawString(VikingXNAGraphics.Global.DefaultFont,
                    distanceLabelString,
                    new Vector2((float)DrawPosition.X, (float)DrawPosition.Y),
                    Color.DarkMagenta,
                    0,
                    new Vector2(0, 0),
                    fontScaleForVolume,
                    SpriteEffects.None,
                    0);

                Parent.spriteBatch.End();
            }

            base.OnDraw(graphicsDevice, scene, basicEffect);
        }

        /// <summary>
        /// Choose a text alignment that puts the label away from the target, and not over the line we are going to draw
        /// </summary>
        /// <param name="origin"></param>
        /// <param name="target"></param>
        /// <returns></returns>
        private Alignment FindTextAlignment(Geometry.Vector2 _origin, Geometry.Vector2 _target)
        {
            VikingXNAGraphics.HorizontalAlignment hAlign = _origin.X < _target.X ? VikingXNAGraphics.HorizontalAlignment.RIGHT : VikingXNAGraphics.HorizontalAlignment.LEFT;
            VikingXNAGraphics.VerticalAlignment vAlign = _origin.Y < _target.Y ? VikingXNAGraphics.VerticalAlignment.BOTTOM : VikingXNAGraphics.VerticalAlignment.TOP;
            return new Alignment { Horizontal = hAlign, Vertical = vAlign };

        }

        /// <summary>
        /// Choose a text anchor that puts the label away from the target, and not over the line we are going to draw
        /// </summary>
        /// <param name="origin"></param>
        /// <param name="target"></param>
        /// <returns></returns>
        private Anchor FindTextAnchor(Geometry.Vector2 origin, Geometry.Vector2 target)
        {
            VikingXNAGraphics.HorizontalAlignment hAlign = origin.X <= target.X ? VikingXNAGraphics.HorizontalAlignment.RIGHT : VikingXNAGraphics.HorizontalAlignment.LEFT;
            VikingXNAGraphics.VerticalAlignment vAlign = origin.Y < target.Y ? VikingXNAGraphics.VerticalAlignment.BOTTOM : VikingXNAGraphics.VerticalAlignment.TOP;
            return new Anchor { Horizontal = hAlign, Vertical = vAlign };

        }

        private string DistanceLabel(LengthMeasurement volumeDistance, LengthMeasurement? mosaicDistance)
        {
            string volume_space_string = DistanceToString(volumeDistance);
            string? mosaic_space_string = DistanceToString(mosaicDistance);
            if (mosaicDistance != null)
            {
                return $"{mosaic_space_string} Mosaic\n{volume_space_string} Volume";
            }
            else
            {
                return volume_space_string;
            }
        }
    }
}
