using Geometry;
using Rectangle = Geometry.Rectangle;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using VikingXNA;
using Vector2 = Microsoft.Xna.Framework.Vector2;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace VikingXNAGraphics
{
    public class ScaledLabelView : LabelView
    {
        private readonly IScene _Scene;

        public ScaledLabelView(string Text, Geometry.Vector2 VolumePosition, Color color, IScene scene, Alignment alignment = null, Anchor anchor = null, double fontSize = 16) : base(Text, VolumePosition, color, alignment, anchor, true, fontSize)
        {
            _Scene = scene;
        }

        public ScaledLabelView(string Text, Geometry.Vector2 VolumePosition, IScene scene, Alignment alignment = null, Anchor anchor = null, double fontSize = 16) : base(Text, VolumePosition, alignment, anchor, true, fontSize)
        {
            _Scene = scene;
        }

        public ScaledLabelView(string Text, LineSegment VolumePosition, IScene scene, Alignment alignment = null, Anchor anchor = null, double lineWidth = 16) : base(Text, VolumePosition, alignment, anchor, true, lineWidth)
        {
            _Scene = scene;
        }

        public ScaledLabelView(string Text, LineSegment VolumePosition, Color color, IScene scene, Alignment alignment = null, Anchor anchor = null, double lineWidth = 16) : base(Text, VolumePosition, color, alignment, anchor, true, lineWidth)
        {
            _Scene = scene;
        }

        public ScaledLabelView(string Text, Geometry.Vector2 VolumePosition, SpriteFont font, IScene scene, Alignment alignment = null, Anchor anchor = null, double fontSize = 16) : base(Text, VolumePosition, font, alignment, anchor, true, fontSize)
        {
            _Scene = scene;
        }

        public override Geometry.Rectangle BoundingRect
        {

            get
            {
                double FontScaleForVolume = ScaleFontSizeToVolume(font, this.FontSize);
                var scaledFont = ScaleForMagnification(FontScaleForVolume, _Scene);
                var unanchoredBoundingRect = UnanchoredUnscaledBoundingRect;

                Geometry.Vector2 label_size = new(unanchoredBoundingRect.Width * scaledFont, unanchoredBoundingRect.Height * scaledFont);
                Geometry.Vector2 half_label_size = label_size / 2.0;

                Geometry.Vector2 origin = Position;
                Geometry.Vector2 offset = new(
                    Anchor.Horizontal == HorizontalAlignment.LEFT ? 0 : Anchor.Horizontal == HorizontalAlignment.RIGHT ? -label_size.X : -half_label_size.X,
                    Anchor.Vertical == VerticalAlignment.BOTTOM ? 0 : Anchor.Vertical == VerticalAlignment.TOP ? -label_size.Y : -half_label_size.Y
                );

                return new Geometry.Rectangle(this.Position + offset, label_size.X, label_size.Y);
            }
        }

    }

    public class LabelView : IText, IColorView, IViewPosition2D, IRenderable, IAnchor, IAlignment
    {
        public readonly Anchor Anchor; //Readonly because we listen to a delegate
        public readonly Alignment Alignment; //Readonly because we listen to a delegate

        HorizontalAlignment IAnchor.Horizontal { get => ((IAnchor)Anchor).Horizontal; set => ((IAnchor)Anchor).Horizontal = value; }
        VerticalAlignment IAnchor.Vertical { get => ((IAnchor)Anchor).Vertical; set => ((IAnchor)Anchor).Vertical = value; }

        HorizontalAlignment IAlignment.Horizontal { get => ((IAnchor)Alignment).Horizontal; set => ((IAnchor)Alignment).Horizontal = value; }
        VerticalAlignment IAlignment.Vertical { get => ((IAnchor)Alignment).Vertical; set => ((IAnchor)Alignment).Vertical = value; }

        /// <summary>
        /// Label must be this large to render
        /// </summary>
        //static float LabelVisibleCutoff = 7f;

        static readonly byte DefaultAlpha = 192;

        /// <summary>
        /// Set by the application from its preferences: whether and how <see cref="Outlined"/> labels get an outline.
        /// Read on every draw, so a preference change shows on the next frame.
        /// </summary>
        public static Func<LabelOutlineStyle> OutlineStyleAccessor { get; set; } = () => LabelOutlineStyle.Off;

        /// <summary>
        /// True draws this label with an outline when <see cref="OutlineStyleAccessor"/> asks for one, so the text stays
        /// readable over both light and dark images. Off for labels that already sit on their own background.
        /// </summary>
        public bool Outlined { get; set; }

        /// <summary>
        /// When set, this label is outlined in this style whatever <see cref="Outlined"/> and <see cref="OutlineStyleAccessor"/> say,
        /// for text that must stay readable on any image (the section number scroll). Null follows the preference.
        /// </summary>
        public LabelOutlineStyle? OutlineStyleOverride { get; set; }

        /// <summary>
        /// Screen-pixel offsets at which the outline copies of the text are drawn, one pixel in each direction. The four
        /// straight ones come first, so <see cref="OutlineFade"/> can drop the diagonals by drawing only the first four.
        /// </summary>
        private static readonly Vector2[] OutlineOffsets =
        [
            new(0, -1), new(-1, 0), new(1, 0), new(0, 1),
            new(-1, -1), new(1, -1), new(-1, 1), new(1, 1),
        ];

        /// <summary>
        /// How strongly a label whose lines are <paramref name="lineHeight"/> screen pixels tall is outlined. From
        /// <see cref="LabelOutlineEffect.FullOutlineTextHeight"/> up the outline is drawn in full. Below it the outline's opacity
        /// falls in proportion, and below half that height the diagonal copies are left out, so on small text the outline no
        /// longer fills the gaps between strokes and covers the letters. An unknown height (NaN) gets the full outline.
        /// </summary>
        /// <returns>The factor to multiply the outline color by (premultiplied, so every channel) and how many of
        /// <see cref="OutlineOffsets"/> to draw.</returns>
        public static (float Opacity, int Copies) OutlineFade(float lineHeight)
        {
            float full = Math.Max(LabelOutlineEffect.FullOutlineTextHeight, 1f);
            if (float.IsNaN(lineHeight) || lineHeight >= full)
                return (1f, OutlineOffsets.Length);

            float opacity = Math.Max(lineHeight, 0f) / full;
            return (opacity, opacity < 0.5f ? 4 : OutlineOffsets.Length);
        }

        /// <summary>
        /// The colors an outlined label is drawn in. The outline keeps the text's alpha.
        /// <see cref="LabelOutlineStyle.BlackTextWhiteOutline"/> leaves the text as it is and outlines it in white.
        /// <see cref="LabelOutlineStyle.WhiteTextBlackOutline"/> turns black text white and outlines it in black. Text in
        /// another color (a flagged annotation's orange, a parent ID's red) keeps its color in both styles, since the
        /// color carries meaning.
        /// </summary>
        public static (Color Text, Color Outline) OutlineColors(Color text, LabelOutlineStyle style)
        {
            switch (style)
            {
                case LabelOutlineStyle.BlackTextWhiteOutline:
                    return (text, new Color((byte)255, (byte)255, (byte)255, text.A));
                case LabelOutlineStyle.WhiteTextBlackOutline:
                    Color recolored = text.R == 0 && text.G == 0 && text.B == 0 ? new Color((byte)255, (byte)255, (byte)255, text.A) : text;
                    return (recolored, new Color((byte)0, (byte)0, (byte)0, text.A));
                default:
                    return (text, text);
            }
        }

        /// <summary>
        /// The color of the annotation this label sits on, when it sits on one (a cell's number on the cell's fill). Lets the
        /// label pick its colors from the fill (<see cref="AnnotationLabelColors"/>). Null when the label sits on the bare image.
        /// </summary>
        public Color? FillColor { get; set; }

        /// <summary>
        /// Screen pixels per line below which an annotation label has no outline (<see cref="AnnotationOutlineOpacity"/>): twice
        /// <see cref="LabelOutlineEffect.FullOutlineTextHeight"/>.
        /// </summary>
        public static float FillOutlineStartHeight => 2f * LabelOutlineEffect.FullOutlineTextHeight;

        /// <summary>Screen pixels per line from which an annotation label has its full outline (<see cref="AnnotationOutlineOpacity"/>).</summary>
        public static float FillOutlineFullHeight => 2f * FillOutlineStartHeight;

        /// <summary>HSV saturation below which a color counts as grey, with no hue for an outline to keep.</summary>
        private const float GreySaturation = 0.1f;

        /// <summary>Highest saturation of the pale version of a hue (<see cref="OutlineInHue"/>), which is at full brightness.</summary>
        private const float LightOutlineSaturation = 0.35f;

        /// <summary>Lowest saturation, and the brightness (HSV value), of the deep version of a hue (<see cref="OutlineInHue"/>).</summary>
        private const float DarkOutlineSaturation = 0.6f;
        private const float DarkOutlineValue = 0.3f;

        /// <summary>
        /// Fill brightness below which a cell's label text is white instead of black (<see cref="AnnotationLabelColors"/>). Cell
        /// labels are black so they read the same everywhere; only a nearly black fill makes them white. A cutoff of 0.5 split
        /// the cells by their type color, so neighbouring blue and yellow cells had white and black numbers (2026-11-16).
        /// </summary>
        public const float WhiteTextFillBrightness = 0.1f;

        /// <summary>Perceived brightness of <paramref name="color"/>, 0 to 1.</summary>
        private static float Brightness(Color color) => ((0.3f * color.R) + (0.59f * color.G) + (0.11f * color.B)) / 255f;

        /// <summary>
        /// <paramref name="color"/>'s hue at another brightness: <paramref name="light"/> gives a pale tint at full brightness,
        /// otherwise a deep shade. A grey has no hue and gives white or black. The alpha is <paramref name="alpha"/>.
        /// </summary>
        public static Color OutlineInHue(Color color, bool light, byte alpha)
        {
            float r = color.R / 255f, g = color.G / 255f, b = color.B / 255f;
            float max = Math.Max(r, Math.Max(g, b));
            float chroma = max - Math.Min(r, Math.Min(g, b));
            float saturation = max > 0 ? chroma / max : 0;
            if (saturation < GreySaturation)
                return light ? new Color((byte)255, (byte)255, (byte)255, alpha) : new Color((byte)0, (byte)0, (byte)0, alpha);

            float hue; // In sixths of a turn, 0 to 6
            if (max == r)
                hue = (g - b) / chroma;
            else if (max == g)
                hue = ((b - r) / chroma) + 2;
            else
                hue = ((r - g) / chroma) + 4;
            if (hue < 0)
                hue += 6;

            float s = light ? Math.Min(saturation, LightOutlineSaturation) : Math.Max(saturation, DarkOutlineSaturation);
            float v = light ? 1f : DarkOutlineValue;
            float c = v * s;
            float x = c * (1 - Math.Abs((hue % 2) - 1));
            float m = v - c;
            (float rr, float gg, float bb) = (int)hue switch
            {
                0 => (c, x, 0f),
                1 => (x, c, 0f),
                2 => (0f, c, x),
                3 => (0f, x, c),
                4 => (x, 0f, c),
                _ => (c, 0f, x),
            };
            return new Color((byte)Math.Round((rr + m) * 255), (byte)Math.Round((gg + m) * 255), (byte)Math.Round((bb + m) * 255), alpha);
        }

        /// <summary>
        /// The colors of an outlined annotation label:
        /// <list type="bullet">
        /// <item>Black or white text on a known <paramref name="fill"/> (a cell's rows) is black, or white on a nearly black fill
        /// (<see cref="WhiteTextFillBrightness"/>), at every size, so it never changes color as the label grows, outlined in
        /// the other of the two.</item>
        /// <item>Text in another color (a flagged annotation's orange, a parent ID's red) keeps its color, which carries
        /// meaning, outlined in its own hue at another brightness: a deep shade of it when it is light and a pale tint when it
        /// is dark (<see cref="OutlineInHue"/>).</item>
        /// <item>Black or white text with no fill takes the colors of <paramref name="style"/> (<see cref="OutlineColors"/>).</item>
        /// </list>
        /// </summary>
        /// <returns>The text color and the outline color at full strength; fade the outline by <see cref="AnnotationOutlineOpacity"/>.</returns>
        public static (Color Text, Color Outline) AnnotationLabelColors(Color text, Color? fill, LabelOutlineStyle style)
        {
            bool neutral = (text.R == 0 && text.G == 0 && text.B == 0) || (text.R == 255 && text.G == 255 && text.B == 255);
            if (!neutral)
                return (text, OutlineInHue(text, light: Brightness(text) <= 0.5f, text.A));

            if (fill is not Color background)
                return OutlineColors(text, style);

            byte value = Brightness(background) >= WhiteTextFillBrightness ? (byte)0 : (byte)255;
            byte other = (byte)(255 - value);
            return (new Color(value, value, value, text.A), new Color(other, other, other, text.A));
        }

        /// <summary>
        /// The opacity of an annotation label's outline, as a factor of the outline color, for text
        /// <paramref name="lineHeight"/> screen pixels per line: none below <see cref="FillOutlineStartHeight"/>, where an
        /// outline covers more of the letters than it separates, rising evenly to full at <see cref="FillOutlineFullHeight"/>.
        /// An unknown height (NaN) gets the full outline.
        /// </summary>
        public static float AnnotationOutlineOpacity(float lineHeight)
        {
            if (float.IsNaN(lineHeight))
                return 1f;

            float start = FillOutlineStartHeight;
            float range = Math.Max(FillOutlineFullHeight - start, 1f);
            return MathHelper.Clamp((lineHeight - start) / range, 0f, 1f);
        }

        /// <summary>The outline style for this label right now, <see cref="LabelOutlineStyle.Off"/> unless it is <see cref="Outlined"/>.</summary>
        private LabelOutlineStyle CurrentOutlineStyle => OutlineStyleOverride ?? (Outlined ? OutlineStyleAccessor() : LabelOutlineStyle.Off);

        /// <summary>
        /// The text color, outline color and outline opacity this label is drawn with at <paramref name="lineHeight"/> screen
        /// pixels per line in outline <paramref name="style"/>. An annotation label (outlined by the preference) follows
        /// <see cref="AnnotationLabelColors"/> and <see cref="AnnotationOutlineOpacity"/>; one with an
        /// <see cref="OutlineStyleOverride"/> (the section number wheel's digits) keeps <see cref="OutlineColors"/> at full strength.
        /// </summary>
        private (Color Text, Color Outline, float Opacity) OutlineFor(LabelOutlineStyle style, float lineHeight)
        {
            if (OutlineStyleOverride.HasValue)
            {
                (Color t, Color o) = OutlineColors(this._Color, style);
                return (t, o, 1f);
            }

            (Color text, Color outline) = AnnotationLabelColors(this._Color, FillColor, style);
            return (text, outline, AnnotationOutlineOpacity(lineHeight));
        }

        /// <summary>
        /// Draws one row of text turned <paramref name="screenRotation"/> radians clockwise on screen, with its outline first
        /// when this label is outlined.
        /// </summary>
        private void DrawRow(SpriteBatch spriteBatch, SpriteFont font, string row, Vector2 position, Vector2 origin, float fontScale, float screenRotation = 0f)
        {
            LabelOutlineStyle style = CurrentOutlineStyle;
            if (style == LabelOutlineStyle.Off)
            {
                spriteBatch.DrawString(font, row, position, this._Color, screenRotation, origin, fontScale, SpriteEffects.None, 0);
                return;
            }

            (Color text, Color outline, float opacity) = OutlineFor(style, font.LineSpacing * Math.Abs(fontScale));
            if (opacity <= 0f)
            {
                spriteBatch.DrawString(font, row, position, text, screenRotation, origin, fontScale, SpriteEffects.None, 0);
                return;
            }

            DrawOutlinedString(spriteBatch, font, row, position, text, outline * opacity, screenRotation, origin, fontScale);
        }

        /// <summary>One way of drawing a label's glyphs, shifted by a screen-pixel offset in a color. Structs, so a draw allocates nothing.</summary>
        private interface IOutlineDraw
        {
            void Draw(Vector2 offset, Color color);
        }

        /// <summary>
        /// The one outline: <paramref name="draw"/> is called with <see cref="OutlineOffsets"/> and <paramref name="outlineColor"/>,
        /// faded for text <paramref name="lineHeight"/> screen pixels tall (<see cref="OutlineFade"/>), then unshifted in
        /// <paramref name="textColor"/>, so the text lies over its outline. Every outlined draw goes through here.
        /// </summary>
        private static void DrawOutlined<T>(T draw, Color textColor, Color outlineColor, float lineHeight = float.NaN) where T : struct, IOutlineDraw
        {
            (float opacity, int copies) = OutlineFade(lineHeight);
            Color faded = outlineColor * opacity;
            for (int i = 0; i < copies; i++)
                draw.Draw(OutlineOffsets[i], faded);

            draw.Draw(Vector2.Zero, textColor);
        }

        private readonly struct StringDraw(SpriteBatch spriteBatch, SpriteFont font, string text, Vector2 position,
            float rotation, Vector2 origin, float scale) : IOutlineDraw
        {
            public void Draw(Vector2 offset, Color color) =>
                spriteBatch.DrawString(font, text, position + offset, color, rotation, origin, scale, SpriteEffects.None, 0);
        }

        private readonly struct TextureDraw(SpriteBatch spriteBatch, Texture2D texture, Vector2 position,
            Vector2 origin, float scale, SpriteEffects effects) : IOutlineDraw
        {
            public void Draw(Vector2 offset, Color color) =>
                spriteBatch.Draw(texture, position + offset, null, color, 0f, origin, scale, effects, 0);
        }

        private readonly struct RectangleDraw(SpriteBatch spriteBatch, Texture2D texture,
            Microsoft.Xna.Framework.Rectangle destination) : IOutlineDraw
        {
            public void Draw(Vector2 offset, Color color)
            {
                Microsoft.Xna.Framework.Rectangle shifted = destination;
                shifted.Offset((int)offset.X, (int)offset.Y);
                spriteBatch.Draw(texture, shifted, null, color);
            }
        }

        /// <summary>
        /// Draws <paramref name="text"/> in <paramref name="textColor"/> over copies of it in <paramref name="outlineColor"/>
        /// shifted one screen pixel in each direction, fainter on small text (<see cref="OutlineFade"/>). The caller has begun
        /// <paramref name="spriteBatch"/>.
        /// </summary>
        public static void DrawOutlinedString(SpriteBatch spriteBatch, SpriteFont font, string text, Vector2 position,
            Color textColor, Color outlineColor, float rotation, Vector2 origin, float scale) =>
            DrawOutlined(new StringDraw(spriteBatch, font, text, position, rotation, origin, scale), textColor, outlineColor,
                font.LineSpacing * Math.Abs(scale));

        /// <summary>
        /// Draws a white-on-clear <paramref name="texture"/> (such as <see cref="ArrowGlyph"/>) tinted like outlined text: in
        /// <paramref name="color"/> over copies in <paramref name="outlineColor"/> shifted one screen pixel each way. The
        /// caller has begun <paramref name="spriteBatch"/>.
        /// </summary>
        public static void DrawOutlinedTexture(SpriteBatch spriteBatch, Texture2D texture, Vector2 position,
            Color color, Color outlineColor, Vector2 origin, float scale, SpriteEffects effects) =>
            DrawOutlined(new TextureDraw(spriteBatch, texture, position, origin, scale, effects), color, outlineColor);

        public Microsoft.Xna.Framework.Color _Color = new((byte)(0),
                                                                                    (byte)(0),
                                                                                    (byte)(0),
                                                                                    DefaultAlpha);
        public Color Color
        {
            get => _Color;
            set => _Color = value;
        }

        public float Alpha
        {
            get => this._Color.GetAlpha();
            set => _Color = this._Color.SetAlpha(value);
        }

        /// <summary>
        /// Direction of the text's baseline in world space: radians counter-clockwise from world +X, with world +Y up the
        /// screen. When non-zero, <see cref="Draw(SpriteBatch, SpriteFont, VikingXNA.IScene)"/> centres the rows on
        /// <see cref="Position"/> and ignores <see cref="Anchor"/> and <see cref="Alignment"/>; text that would read
        /// upside down on screen is turned half a turn.
        /// </summary>
        public float Rotation
        {
            get; set;
        } = 0f;

        private double _MaxLineWidth = double.MaxValue;

        public double MaxLineWidth
        {
            get => _MaxLineWidth;
            set
            {
                if (_MaxLineWidth != value)
                    InvalidateTexture();
                _IsMeasured = _MaxLineWidth == value && _IsMeasured;
                _MaxLineWidth = value;
            }
        }

        private SpriteFont _font = null;

        /// <summary>
        /// Font used for this label
        /// </summary>
        public SpriteFont font
        {
            get => _font;
            set
            {
                _IsMeasured = _font == value && _IsMeasured;
                _font = value;
            }
        }

        private double _FontSize;

        /// <summary>
        /// Font size should be the size of the font in volume space pixels
        /// </summary>
        public double FontSize
        {
            get => _FontSize;
            set
            {
                if (_FontSize != value)
                    InvalidateTexture();
                _IsMeasured = _IsMeasured && _FontSize == value;
                _FontSize = value;
            }
        }

        protected static double ScaleFontSizeToVolume(SpriteFont font, double fontsize) => fontsize / font.LineSpacing;

        /// <summary>
        /// We have to scale the font to match the scale we need to use for the label sprites.
        /// </summary>
        //private double _FontSizeScaledToVolume;

        private bool _IsMeasured = false;
        private string[] _Rows = null; //The label text divided across rows
        private Vector2[] _RowMeasurements; // Measurements for each row

        // Texture caching for async rendering
        private RenderTarget2D _LabelTexture;
        private bool _TextureGenerating = false;
        private bool _TextureInvalidated = true;
        private CancellationTokenSource _TextureGenerationCts;

        // The same label as a LabelOutlineMap, for LabelOutlineEffect. Made on first use and kept until the label changes.
        private RenderTarget2D _OutlineMap;
        private bool _OutlineMapGenerating = false;
        private CancellationTokenSource _OutlineMapCts;

        /// <summary>
        /// True if the label should change size as the user zooms in and out.  Used to keep the label proportional to other objects rendered in a scene.
        /// False if the label is a constant size regarless of the scene.  Used for informational labels that aren't attached to objects in the scene.
        /// </summary>
        public bool ScaleFontWithScene { get; set; }

        public LabelView(string Text, Geometry.Vector2 VolumePosition, Color color, Alignment alignment = null, Anchor anchor = null, bool scaleFontWithScene = true, double fontSize = 16.0)
            : this(Text, VolumePosition, Global.DefaultFont, alignment, anchor, scaleFontWithScene, fontSize)
        {
            this._Color = color;
        }

        public LabelView(string Text, Geometry.Vector2 VolumePosition, Alignment alignment = null, Anchor anchor = null, bool scaleFontWithScene = true, double fontSize = 16.0)
            : this(Text, VolumePosition, Global.DefaultFont, alignment, anchor, scaleFontWithScene, fontSize)
        {
        }

        public LabelView(string Text, LineSegment VolumePosition, Alignment alignment = null, Anchor anchor = null, bool scaleFontWithScene = true, double lineWidth = 16.0)
            : this(Text, VolumePosition.PointAlongLine(0.5), Global.DefaultFont, alignment, anchor, scaleFontWithScene, lineWidth)
        {
            Geometry.Vector2 direction = VolumePosition.Direction;
            this.Rotation = (float)Math.Atan2(direction.Y, direction.X);
        }

        public LabelView(string Text, LineSegment VolumePosition, Color color, Alignment alignment = null, Anchor anchor = null, bool scaleFontWithScene = true, double lineWidth = 16.0)
            : this(Text, VolumePosition, alignment, anchor, scaleFontWithScene, lineWidth)
        {
            Geometry.Vector2 direction = VolumePosition.Direction;
            this.Rotation = (float)Math.Atan2(direction.Y, direction.X);
            this.Color = color;
        }

        public LabelView(string Text, Geometry.Vector2 VolumePosition, SpriteFont font, Alignment alignment = null, Anchor anchor = null, bool scaleFontWithScene = true, double fontSize = 16.0)
        {
            this.font = font;
            this._FontSize = fontSize;
            this.Text = Text;
            this.Position = VolumePosition;
            //Create copies of anchor and alignment so we can set OnChange action properly
            this.Anchor = anchor is null ? new Anchor { Horizontal = HorizontalAlignment.CENTER, Vertical = VerticalAlignment.CENTER } : new Anchor { Horizontal = anchor.Horizontal, Vertical = anchor.Vertical };
            this.Alignment = alignment is null ? new Alignment { Horizontal = HorizontalAlignment.CENTER, Vertical = VerticalAlignment.CENTER } : new Alignment { Horizontal = alignment.Horizontal, Vertical = alignment.Vertical };
            this.ScaleFontWithScene = scaleFontWithScene;
        }

        private string _Text;
        public string Text
        {
            get => _Text;
            set
            {
                if (_Text != value)
                InvalidateTexture();
                _IsMeasured = _IsMeasured && _Text == value;
                _Text = value;
            }
        }

        private Geometry.Vector2 _Position;
        public Geometry.Vector2 Position
        {
            get => _Position;
            set => _Position = value;
        }

        /// <summary>
        /// Returns the measured bounding box of the text in the label.  It does not scale the bounding box to the scene if needed or translate the bounding box according to the anchor.
        /// </summary>
        protected Geometry.Rectangle UnanchoredUnscaledBoundingRect
        {
            get
            {
                if (!_IsMeasured)
                {
                    MeasureLabel();
                }

                var Width = _RowMeasurements.Max(m => m.X);
                var Height = _RowMeasurements.Sum(m => m.Y);

                return new Geometry.Rectangle(this.Position, Width, Height);
            }
        }


        public virtual Geometry.Rectangle BoundingRect
        {

            get
            {
                double FontScaleForVolume = ScaleFontSizeToVolume(font, this.FontSize);
                var unanchoredBoundingRect = UnanchoredUnscaledBoundingRect;

                Geometry.Vector2 label_size = new(unanchoredBoundingRect.Width * FontScaleForVolume, unanchoredBoundingRect.Height * FontScaleForVolume);
                Geometry.Vector2 half_label_size = label_size / 2.0;

                Geometry.Vector2 origin = Position;
                Geometry.Vector2 offset = new(
                    Anchor.Horizontal == HorizontalAlignment.LEFT ? 0 : Anchor.Horizontal == HorizontalAlignment.RIGHT ? -label_size.X : -half_label_size.X,
                    Anchor.Vertical == VerticalAlignment.BOTTOM ? 0 : Anchor.Vertical == VerticalAlignment.TOP ? -label_size.Y : -half_label_size.Y
                    );

                return new Geometry.Rectangle(this.Position + offset, label_size.X, label_size.Y);
            }
        }

        /// <summary>
        /// Returns the measured bounding box of the text in the label.
        /// This bounding rect is not scaled for magnification if ScaleFontSizeForMagnification is set to true
        /// </summary>
        public Geometry.Rectangle GetAnchoredBoundingRect(IScene scene)
        {
            if (!_IsMeasured)
            {
                MeasureLabel();
            }

            double FontScaleForVolume = ScaleFontSizeToVolume(font, this.FontSize);

            double Width = _RowMeasurements.Max(m => m.X);
            double Height = _RowMeasurements.Sum(m => m.Y);

            Geometry.Vector2 label_size = new(Width * FontScaleForVolume, Height * FontScaleForVolume);
            Geometry.Vector2 half_label_size = label_size / 2.0;

            Geometry.Vector2 origin = Position;
            Geometry.Vector2 offset = new(
                Anchor.Horizontal == HorizontalAlignment.LEFT ? 0 : Anchor.Horizontal == HorizontalAlignment.RIGHT ? -label_size.X : -half_label_size.X,
                Anchor.Vertical == VerticalAlignment.BOTTOM ? 0 : Anchor.Vertical == VerticalAlignment.TOP ? -label_size.Y : -half_label_size.Y
            );

            return new Geometry.Rectangle(this.Position + offset, Width * FontScaleForVolume, Height * FontScaleForVolume);
        }


        /// <summary>
        /// Fonts are always the same size, they aren't rendered on a texture or anything.  So we have to scale the font according to the magnification requested by the viewer.
        /// </summary>
        /// <param name="MagnificationFactor"></param>
        /// <returns>Fraction (0 to 1) of the screen's Y-axis the font will display upon. </returns>
        protected double ScaleForMagnification(double FontSize, VikingXNA.IScene scene)
        {
            Vector3 center = scene.Viewport.Project(Position.ToXNAVector3(0), scene.Projection, scene.View, scene.World);
            Vector3 topedge = scene.Viewport.Project(Position.ToXNAVector3(0) - new Vector3(0, (float)FontSize / 2, 0), scene.Projection, scene.View, scene.World);
            //return FontSize / scene.Camera.Downsample;
            return (topedge.Y - center.Y) * 2;
        }


        /// <summary>
        /// What does the font size need to be to fit the provided bounds?
        /// </summary>
        /// <param name="bbox"></param>
        /// <param name="Padding_factor">Scalar to indicate how much padding to add around text. 1.05 = 5% additional space around text</param>
        /// <returns></returns>
        public double GetFontSizeToFitBounds(Geometry.Rectangle bbox, Geometry.Vector2? Padding_factor = null)
        {
            Padding_factor ??= new Geometry.Vector2(1, 1);
            //Determine how to fix the text within the width of the rectangle

            double FontScaleForVolume = ScaleFontSizeToVolume(font, this.FontSize);
            string[] Rows = this.Text.Split('\n');
            //int MinRows = Rows.Length;
            Vector2[] RowMeasurements = font.MeasureStrings(Rows);

            //List<string> row_list = Rows.ToList();

            double bbox_aspect = bbox.Width / bbox.Height;

            double text_width = RowMeasurements.Max(m => m.X);
            double text_height = RowMeasurements.Sum(m => m.Y);
            double row_height = RowMeasurements.Average(m => m.Y);

            double padded_width = text_width * Padding_factor.Value.X;
            double padded_height = text_height * Padding_factor.Value.Y;

            //            double text_aspect = text_width / text_height;
            //            double padded_text_aspect = padded_width / padded_height;

            double horz_font_scale = bbox.Width / padded_width;
            double vert_font_scale = bbox.Height / padded_height;

            return Math.Min(horz_font_scale, vert_font_scale) * font.LineSpacing;

            //If our text is wider than our bbox aspect, add rows until our aspect is smaller
            //TODO: I'm not going to deal with wrapping text yet.  It could be flag that is added later
            /*
            while(text_aspect > bbox_aspect)
            {
                //Try wrapping the longest row of text to reduce the width of the text
                int widest_row = 0;
                for (int iRow = row_list.Count-1; iRow >= 0; iRow--)
                {
                    if(RowMeasurements[iRow].X == text_width)
                    {
                        
                    }
                }
                
            }
            */
        }

        /// <summary>
        /// Largest line height a label scaled with the scene is drawn at, as a fraction of the view's height (James, q000956,
        /// 2026-12-06). Below it labels grow with zoom; past it they stay this size, centred where they were, so close zoom
        /// shows the tissue instead of text.
        /// </summary>
        public const double MaximumScreenFraction = 1.0 / 12.0;

        /// <summary>
        /// Factor (0 to 1] that shrinks a label whose lines are <paramref name="fontSizeInScreenPixels"/> tall to
        /// <see cref="MaximumScreenFraction"/> of a view <paramref name="viewportHeight"/> pixels tall; 1 when it fits.
        /// </summary>
        public static float ScreenCapFactor(double fontSizeInScreenPixels, double viewportHeight)
        {
            double cap = viewportHeight * MaximumScreenFraction;
            if (!(cap > 0) || !(fontSizeInScreenPixels > cap))
                return 1f;
            return (float)(cap / fontSizeInScreenPixels);
        }

        private static bool IsLabelTooSmallToSee(double fontSizeInScreenFraction) => fontSizeInScreenFraction < (1.0 / 200.0); //Don't show if label is < 5% of screen's height

        /// <summary>
        /// True when a label of <paramref name="volumeFontSize"/> at <paramref name="position"/> would be large enough to
        /// read in <paramref name="scene"/>, using the same screen-fraction rule as <see cref="IsVisible"/>. Callers that
        /// have not built a <see cref="LabelView"/> yet (for example deferred closed-curve layout) use this to decide
        /// whether layout work is worth starting.
        /// </summary>
        public static bool IsVolumeFontReadable(double volumeFontSize, Geometry.Vector2 position, VikingXNA.Scene scene)
        {
            if (scene.Viewport.Height <= 0)
                return false;

            double fontSizeInScreenPixels = ScreenPixelsForVolumeFont(volumeFontSize, position, scene);
            return !IsLabelTooSmallToSee(fontSizeInScreenPixels / scene.Viewport.Height);
        }

        /// <summary>Screen-pixel height of a volume-space font at <paramref name="position"/>, matching <see cref="ScaleForMagnification"/>.</summary>
        private static double ScreenPixelsForVolumeFont(double volumeFontSize, Geometry.Vector2 position, VikingXNA.Scene scene)
        {
            Vector3 center = scene.Viewport.Project(position.ToXNAVector3(0), scene.Projection, scene.View, scene.World);
            Vector3 topedge = scene.Viewport.Project(
                position.ToXNAVector3(0) - new Vector3(0, (float)volumeFontSize / 2, 0),
                scene.Projection, scene.View, scene.World);
            return (topedge.Y - center.Y) * 2;
        }

        public bool IsVisible(VikingXNA.Scene scene)
        {
            if (font is null) //The first time draw is called font is initialized.  So allow us to draw if we haven't initialized font yet.
                return true;

            double fontSizeInScreenPixels = ScaleForMagnification(this.FontSize, scene);

            //Don't draw labels if no human could read them
            return !IsLabelTooSmallToSee(fontSizeInScreenPixels / scene.Viewport.Height);
        }



        private static int NumberOfNewlines(string label) => label.Count(c => '\n' == c);

        /// <summary>
        /// Remove newlines from string, and push portion after the newline back on the stack
        /// </summary>
        /// <param name="strStack"></param>
        /// <param name="word"></param>
        /// <returns></returns>
        private static string SplitNewlines(Stack<string> strStack, string word, out bool NewlineFound)
        {
            NewlineFound = false;
            if (!word.Contains('\n'))
                return word;

            NewlineFound = true;
            string[] parts = word.Split(['\n'], 2);
            strStack.Push(parts[1]);
            return parts[0];
        }

        #region Multiline support
        /// <summary>
        /// Divide the label into multiple lines of no more than LineWidth size
        /// </summary>
        /// <param name="label">Text to display</param>
        /// <param name="LineWidth">Maximum length of a line of text</param>
        /// <param name="OutputRowMeasurements">Output parameter of the bounding box for each row of text</param>
        /// <returns>An array of each row's text</returns>
        private static string[] WrapText(string label, SpriteFont font, double fontScale, double LineWidth, out Vector2[] OutputRowMeasurements)
        {
            //Split the string at the first space before the midpoint
            Vector2 FullLabelMeasurement = font.MeasureString(label);
            int MaxRows = (int)Math.Ceiling((double)(FullLabelMeasurement.X * fontScale) / LineWidth) + NumberOfNewlines(label);
            //string[] labelParts = label.Split();
            Stack<string> labelStack = new(((IEnumerable<string>)label.Split([' ', '\r'], StringSplitOptions.RemoveEmptyEntries)).Reverse());

            //Shortcut the case where the label fits on one line
            if (FullLabelMeasurement.X * fontScale <= LineWidth && !label.Contains('\n'))
            {
                OutputRowMeasurements = [FullLabelMeasurement];
                return [label];
            }

            string[] rows = new string[MaxRows];
            Vector2[] rowMeasurements = new Vector2[MaxRows];

            int iRow = 0;
            while (labelStack.Count > 0)
            {
                string word = SplitNewlines(labelStack, labelStack.Pop(), out bool RequireNewRow);
                if (string.IsNullOrEmpty(rows[iRow])) //The row is still empty
                {
                    rows[iRow] = word;
                    rowMeasurements[iRow] = font.MeasureString(word);

                    //Check if we already exceeded the max width of the row with the first string added
                    if (rowMeasurements[iRow].X * fontScale > LineWidth)
                    {
                        RequireNewRow = true;
                    }
                }
                else
                {
                    string concatedatedRow = rows[iRow] + " " + word;
                    Vector2 concatenatedRowMeasurement = font.MeasureString(concatedatedRow);
                    if (concatenatedRowMeasurement.X * fontScale > LineWidth)  // The word makes the row too long
                    {
                        RequireNewRow = true;

                        labelStack.Push(word); //Push the word that exceeded the length back on the stack so we don't lose it. 

                        //rows[iRow + 1] = word;
                        //rowMeasurements[iRow + 1] = font.MeasureString(word);
                        // rowMeasurement[iRow] = font.MeasureString(rows[iRow]); //Measured the last time we added a word to this row
                    }
                    else //The word fits on the row
                    {
                        rows[iRow] = concatedatedRow;
                        rowMeasurements[iRow] = concatenatedRowMeasurement;
                    }
                }

                if (RequireNewRow)
                {
                    iRow++;
                    if (iRow >= MaxRows && labelStack.Count > 0)
                    {
                        //Replace the last three characters with "..." to indicate there was more text.
                        rows[iRow - 1] = rows[iRow - 1].Insert(rows[iRow - 1].Length - 3 < 0 ? 0 : rows[iRow - 1].Length - 3, "...");
                        break;
                    }
                }
            }


            rows = [.. rows.Where(r => !string.IsNullOrEmpty(r))];
            int NumRows = rows.Length;

            OutputRowMeasurements = new Vector2[NumRows];
            Array.Copy(rowMeasurements, OutputRowMeasurements, NumRows);

            return rows;
        }

        #endregion

        public static void Draw(SpriteBatch spriteBatch, SpriteFont font, VikingXNA.IScene scene, ICollection<LabelView> Labels)
        {
            if (Labels is null)
                return;

            if (Labels.Count == 0)
                return;

            font ??= Global.DefaultFont;


            BlendState originalBlendState = spriteBatch.GraphicsDevice.BlendState;
            DepthStencilState originalDepthState = spriteBatch.GraphicsDevice.DepthStencilState;
            RasterizerState originalRasterizerState = spriteBatch.GraphicsDevice.RasterizerState;
            SamplerState originalSamplerState = spriteBatch.GraphicsDevice.SamplerStates[0];
            SamplerState originalVSamplerState = spriteBatch.GraphicsDevice.VertexSamplerStates[0];

            // End must run even if a label draw throws; a skipped End leaves SpriteBatch open for the rest of the frame.
            bool batchBegun = false;
            try
            {
                spriteBatch.Begin();
                batchBegun = true;

                foreach (LabelView label in Labels.Where(l => l != null))
                {
                    label.Draw(spriteBatch, font, scene as VikingXNA.Scene);
                }
            }
            finally
            {
                if (batchBegun)
                    spriteBatch.End();

                if (originalBlendState != null)
                    spriteBatch.GraphicsDevice.BlendState = originalBlendState;

                if (originalDepthState != null)
                    spriteBatch.GraphicsDevice.DepthStencilState = originalDepthState;

                if (originalRasterizerState != null)
                    spriteBatch.GraphicsDevice.RasterizerState = originalRasterizerState;

                if (originalSamplerState != null)
                    spriteBatch.GraphicsDevice.SamplerStates[0] = originalSamplerState;

                if (originalVSamplerState != null)
                    spriteBatch.GraphicsDevice.VertexSamplerStates[0] = originalVSamplerState;
            }


        }

        /*
        private Vector2 PositionAdjustmentForAnchro(Vector2 v, Anchor anchor)
        {
            Vector2 v; 

            switch (Anchor.Horizontal)
            {
                case HorizontalAlignment.CENTER:
                    break;
                case HorizontalAlignment.LEFT:
                    v.X = -(row_measurement.X / 2.0f);
                case HorizontalAlignment.RIGHT:
                    return new Vector2(v.X + (row_measurement.X / 2.0f), v.Y);
                default:
                    throw new InvalidOperationException(string.Format("Unexpected horizontal alignment {0}", Anchor.Horizontal)); 
            } 
        
            switch (Anchor.Vertical)
            {
                case VerticalAlignment.CENTER:
                    return v;
                case VerticalAlignment.TOP:
                    return new Vector2(v.X, v.Y - (row_measurement.Y / 2.0f));
                case VerticalAlignment.BOTTOM:
                    return new Vector2(v.X, v.Y + (row_measurement.Y / 2.0f));
                default:
                    throw new InvalidOperationException(string.Format("Unexpected vertical alignment {0}", Anchor.Vertical));

            }
            return v;

        }
        */


        private static Vector2 AlignmentAdjustmentForRow(Vector2 row_measurement, Geometry.Rectangle bounds, Vector2 max_row_size, Alignment alignment)
        {
            Vector2 origin = new();

            origin.X = alignment.Horizontal switch
            {
                HorizontalAlignment.CENTER => (row_measurement.X - max_row_size.X) / 2.0f,
                HorizontalAlignment.LEFT => 0,
                HorizontalAlignment.RIGHT => row_measurement.X - max_row_size.X,
                _ => throw new InvalidOperationException(string.Format("Unexpected horizontal alignment {0}", alignment.Horizontal)),
            };
            origin.Y = alignment.Vertical switch
            {
                VerticalAlignment.CENTER => (row_measurement.Y - max_row_size.Y) / 2.0f,
                VerticalAlignment.TOP => 0,
                VerticalAlignment.BOTTOM => row_measurement.Y - max_row_size.Y,
                _ => throw new InvalidOperationException(string.Format("Unexpected vertical alignment {0}", alignment.Vertical)),
            };
            return origin;
        }

        private void MeasureLabel()
        {
            double FontScaleForVolume = ScaleFontSizeToVolume(font, this.FontSize);
            this._Rows = WrapText(this.Text, this.font, FontScaleForVolume, this.MaxLineWidth, out this._RowMeasurements);
            _IsMeasured = true;
        }

        #region Texture Caching

        /// <summary>
        /// Begin async texture generation for this label.
        /// Cancels any in-progress generation if label properties have changed.
        /// </summary>
        private void BeginInvokeGenerateTexture(GraphicsDevice device, SpriteBatch spriteBatch, SpriteFont font)
        {
            if (_TextureGenerating)
                return;

            // Cancel any previous generation
            _TextureGenerationCts?.Cancel();
            _TextureGenerationCts?.Dispose();
            _TextureGenerationCts = new CancellationTokenSource();
            var token = _TextureGenerationCts.Token;

            _TextureGenerating = true;

            GpuSynchronizationManager.RunTask(() =>
            {
                if (token.IsCancellationRequested)
                {
                    _TextureGenerating = false;
                    return;
                }

                var texture = CreateTextureForLabel(device, font);

                // Only assign if not cancelled
                if (!token.IsCancellationRequested)
                {
                    _LabelTexture?.Dispose();
                    _LabelTexture = texture;
                    _TextureInvalidated = false;
                }
                else
                {
                    texture?.Dispose();
                }

                _TextureGenerating = false;
            }, token);
        }

        /// <summary>
        /// Get the cached label texture, or trigger generation if needed.
        /// Returns null if texture is not ready yet.
        /// </summary>
        protected Texture2D GetOrCreateLabelTexture(GraphicsDevice device, SpriteBatch spriteBatch, SpriteFont font)
        {
            if (_TextureInvalidated || _LabelTexture == null)
            {
                BeginInvokeGenerateTexture(device, spriteBatch, font);
                return null; // Texture not ready yet
            }

            if (_LabelTexture.IsDisposed)
            {
                _LabelTexture = null;
                _TextureInvalidated = true;
                BeginInvokeGenerateTexture(device, spriteBatch, font);
                return null; // Texture not ready yet
            }

            return _LabelTexture;
        }

        /// <summary>
        /// Create a texture for this label, rendering text in white so color can be applied as tint at draw time.
        /// Supports multi-line text using existing _Rows and _RowMeasurements.
        /// Uses a dedicated SpriteBatch so async generation cannot nest Begin on the caller's shared batch.
        /// </summary>
        private RenderTarget2D CreateTextureForLabel(GraphicsDevice device, SpriteFont font)
        {
            if (string.IsNullOrEmpty(this.Text) || font == null)
                return null;

            // Ensure label is measured
            if (!_IsMeasured)
            {
                MeasureLabel();
            }

            if (_Rows == null || _Rows.Length == 0)
                return null;

            // Calculate texture dimensions based on row measurements
            double FontScaleForVolume = ScaleFontSizeToVolume(font, this.FontSize);
            float fontScale = (float)FontScaleForVolume;

            float maxWidth = _RowMeasurements.Max(r => r.X) * fontScale;
            float totalHeight = _RowMeasurements.Sum(r => r.Y) * fontScale;

            if (maxWidth <= 0 || totalHeight <= 0)
                return null;

            RenderTarget2D target = new(device, (int)Math.Ceiling(maxWidth), (int)Math.Ceiling(totalHeight), 
                mipMap: true, preferredFormat: SurfaceFormat.Color, preferredDepthFormat: DepthFormat.None);

            // Save current render targets
            RenderTargetBinding[] oldRenderTargets = device.GetRenderTargets();
            
            device.SetRenderTarget(target);
            device.Clear(Color.Transparent);

            // Own batch for offscreen text; spriteBatch is only used for device affinity and must not be nested.
            using (SpriteBatch offlineBatch = new(device))
            {
                offlineBatch.Begin();
                float yPos = 0;
                for (int iRow = 0; iRow < _Rows.Length; iRow++)
                {
                    offlineBatch.DrawString(font, _Rows[iRow], new Vector2(0, yPos), Color.White,
                        0f, Vector2.Zero, fontScale, SpriteEffects.None, 0);
                    yPos += _RowMeasurements[iRow].Y * fontScale;
                }
                offlineBatch.End();
            }

            // Restore render targets
            device.SetRenderTargets(oldRenderTargets);

            return target;
        }

        /// <summary>
        /// Invalidate and dispose the cached texture.
        /// Cancels any in-progress generation.
        /// </summary>
        private void InvalidateTexture()
        {
            // Cancel any in-progress generation
            _TextureGenerationCts?.Cancel();
            _TextureGenerationCts?.Dispose();
            _TextureGenerationCts = null;

            _TextureInvalidated = true;
            _TextureGenerating = false;
            _LabelTexture?.Dispose();
            _LabelTexture = null;

            _OutlineMapCts?.Cancel();
            _OutlineMapCts?.Dispose();
            _OutlineMapCts = null;
            _OutlineMapGenerating = false;
            _OutlineMap?.Dispose();
            _OutlineMap = null;
        }

        /// <summary>
        /// The label as a <see cref="LabelOutlineMap"/> picture (padded by <see cref="LabelOutlineMap.DefaultRange"/> pixels on every side),
        /// or null while it is made, which starts here. The picture is made on the GPU thread like the plain label texture.
        /// </summary>
        private Texture2D GetOrCreateOutlineMap(GraphicsDevice device, SpriteFont font)
        {
            if (_OutlineMap is { IsDisposed: false })
                return _OutlineMap;

            _OutlineMap = null;
            if (_OutlineMapGenerating)
                return null;

            _OutlineMapCts?.Cancel();
            _OutlineMapCts?.Dispose();
            _OutlineMapCts = new CancellationTokenSource();
            CancellationToken token = _OutlineMapCts.Token;
            _OutlineMapGenerating = true;
            GpuSynchronizationManager.RunTask(() =>
            {
                RenderTarget2D map = token.IsCancellationRequested ? null : CreateOutlineMapForLabel(device, font);
                if (map is not null && token.IsCancellationRequested)
                {
                    map.Dispose();
                    map = null;
                }

                if (map is not null)
                    _OutlineMap = map;

                _OutlineMapGenerating = false;
            }, token);

            return null;
        }

        /// <summary>
        /// Renders the label's text, measures how far every pixel lies from it on the CPU (<see cref="LabelOutlineMap.Build"/>) and returns the
        /// result as a mipmapped render target, so it can be drawn at any size.
        /// </summary>
        private RenderTarget2D CreateOutlineMapForLabel(GraphicsDevice device, SpriteFont font)
        {
            if (string.IsNullOrEmpty(this.Text) || font == null)
                return null;

            if (!_IsMeasured)
                MeasureLabel();

            if (_Rows == null || _Rows.Length == 0)
                return null;

            float fontScale = (float)ScaleFontSizeToVolume(font, this.FontSize);
            float maxWidth = _RowMeasurements.Max(r => r.X) * fontScale;
            float totalHeight = _RowMeasurements.Sum(r => r.Y) * fontScale;
            if (maxWidth <= 0 || totalHeight <= 0)
                return null;

            int pad = LabelOutlineMap.DefaultRange;
            int width = (int)Math.Ceiling(maxWidth) + 2 * pad;
            int height = (int)Math.Ceiling(totalHeight) + 2 * pad;

            RenderTargetBinding[] oldRenderTargets = device.GetRenderTargets();
            Color[] pixels = new Color[width * height];
            using (RenderTarget2D text = new(device, width, height, mipMap: false, preferredFormat: SurfaceFormat.Color, preferredDepthFormat: DepthFormat.None))
            {
                device.SetRenderTarget(text);
                device.Clear(Color.Transparent);
                using (SpriteBatch batch = new(device))
                {
                    batch.Begin();
                    float yPos = pad;
                    for (int iRow = 0; iRow < _Rows.Length; iRow++)
                    {
                        batch.DrawString(font, _Rows[iRow], new Vector2(pad, yPos), Color.White, 0f, Vector2.Zero, fontScale, SpriteEffects.None, 0);
                        yPos += _RowMeasurements[iRow].Y * fontScale;
                    }

                    batch.End();
                }

                device.SetRenderTargets(oldRenderTargets);
                text.GetData(pixels);
            }

            byte[] coverage = new byte[pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
                coverage[i] = pixels[i].A;

            byte[] packed = LabelOutlineMap.Build(coverage, width, height, pad, totalHeight / _Rows.Length);
            using Texture2D source = new(device, width, height, false, SurfaceFormat.Color);
            source.SetData(packed);

            // Drawing it into a mipmapped target is what generates the smaller levels.
            RenderTarget2D map = new(device, width, height, mipMap: true, preferredFormat: SurfaceFormat.Color, preferredDepthFormat: DepthFormat.None);
            device.SetRenderTarget(map);
            device.Clear(Color.Transparent);
            using (SpriteBatch batch = new(device))
            {
                batch.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp);
                batch.Draw(source, Vector2.Zero, Color.White);
                batch.End();
            }

            device.SetRenderTargets(oldRenderTargets);
            return map;
        }

        /// <summary>
        /// Draws this label with <see cref="LabelOutlineEffect"/>: the text in <see cref="Color"/>, a border and an optional shadow, centred on
        /// <paramref name="screenPosition"/>. The caller has begun <paramref name="spriteBatch"/> with the effect and called
        /// <see cref="LabelOutlineEffect.Apply"/>. Returns false, drawing nothing, while the label's picture is still being made (it is
        /// started here and is ready within a frame or two), so the caller can skip it or draw it another way outside the effect's batch.
        /// </summary>
        public bool DrawWithOutlineMap(SpriteBatch spriteBatch, SpriteFont font, GraphicsDevice device, Vector2 screenPosition, float drawScale = 1.0f)
        {
            if (string.IsNullOrEmpty(this.Text) || font == null)
                return true;

            this.font = font;
            Texture2D map = GetOrCreateOutlineMap(device, font);
            if (map is null)
                return false;

            float width = map.Width * drawScale;
            float height = map.Height * drawScale;
            Microsoft.Xna.Framework.Rectangle destination = new(
                (int)Math.Round(screenPosition.X - width / 2f), (int)Math.Round(screenPosition.Y - height / 2f),
                (int)Math.Round(width), (int)Math.Round(height));
            spriteBatch.Draw(map, destination, this._Color);
            return true;
        }

        /// <summary>
        /// Draw the label using cached texture with color tinting (for screen-space rendering).
        /// Falls back to direct DrawString if texture is not ready yet.
        /// </summary>
        /// <param name="spriteBatch">SpriteBatch for rendering</param>
        /// <param name="font">Font to use (for fallback rendering)</param>
        /// <param name="device">GraphicsDevice (for texture generation)</param>
        /// <param name="screenPosition">Screen-space position to draw at</param>
        /// <param name="drawScale">Scale factor at draw time (e.g. 1.0 to 2.0). Texture is drawn at base size * drawScale without regenerating.</param>
        /// <summary>SpriteBatch uses premultiplied alpha blending, so a tint must be premultiplied for its opacity to work.</summary>
        private static Color Premultiply(Color color) => new(
            (byte)(color.R * color.A / 255),
            (byte)(color.G * color.A / 255),
            (byte)(color.B * color.A / 255),
            color.A);

        public void DrawWithTexture(SpriteBatch spriteBatch, SpriteFont font, GraphicsDevice device, Vector2 screenPosition, float drawScale = 1.0f)
        {
            if (string.IsNullOrEmpty(this.Text) || font == null)
                return;

            // Ensure font is set
            this.font = font;

            // Ensure label is measured
            if (!_IsMeasured)
            {
                MeasureLabel();
            }

            if (_Rows == null || _Rows.Length == 0)
                return;

            // Try to get cached texture
            Texture2D texture = GetOrCreateLabelTexture(device, spriteBatch, font);

            if (texture == null)
            {
                // Texture not ready yet - fall back to direct DrawString
                double FontScaleForVolume = ScaleFontSizeToVolume(font, this.FontSize);
                float fontScale = (float)FontScaleForVolume * drawScale;

                // Calculate total height for centering
                float totalHeight = _RowMeasurements.Sum(r => r.Y) * fontScale;
                float maxWidth = _RowMeasurements.Max(r => r.X) * fontScale;

                // Draw all rows, centered vertically
                float yPos = screenPosition.Y - totalHeight / 2.0f;
                for (int iRow = 0; iRow < _Rows.Length; iRow++)
                {
                    Vector2 rowMeasurement = _RowMeasurements[iRow] * fontScale;
                    Vector2 drawPos = new Vector2(
                        screenPosition.X - maxWidth / 2.0f,
                        yPos
                    );
                    DrawRow(spriteBatch, font, _Rows[iRow], drawPos, Vector2.Zero, fontScale);
                    yPos += rowMeasurement.Y;
                }
            }
            else
            {
                // Draw texture with color tint at draw-time scale (no texture regeneration)
                // SpriteBatch uses premultiplied alpha blend, so tint must be premultiplied for opacity to work
                float textureWidth = texture.Width * drawScale;
                float textureHeight = texture.Height * drawScale;

                // Center the texture at the screen position
                Vector2 drawPos = new Vector2(
                    screenPosition.X - textureWidth / 2.0f,
                    screenPosition.Y - textureHeight / 2.0f
                );

                var destRect = new Microsoft.Xna.Framework.Rectangle((int)drawPos.X, (int)drawPos.Y, (int)textureWidth, (int)textureHeight);
                LabelOutlineStyle style = CurrentOutlineStyle;
                float lineHeight = textureHeight / _Rows.Length;
                if (style == LabelOutlineStyle.Off)
                {
                    spriteBatch.Draw(texture, destRect, null, Premultiply(this._Color));
                }
                else
                {
                    (Color textColor, Color outlineColor, float opacity) = OutlineFor(style, lineHeight);
                    if (opacity <= 0f)
                        spriteBatch.Draw(texture, destRect, null, Premultiply(textColor));
                    else
                        DrawOutlined(new RectangleDraw(spriteBatch, texture, destRect), Premultiply(textColor), Premultiply(outlineColor) * opacity, lineHeight);
                }
            }
        }

        #endregion

        /// <summary>
        /// Draw a single label. 
        /// The caller is expected to call Begin and End on the sprite batch.  They should also preserve all state on the graphics device. 
        /// </summary>
        /// <param name="spriteBatch"></param>
        /// <param name="font"></param>
        /// <param name="scene"></param>
        public void Draw(Microsoft.Xna.Framework.Graphics.SpriteBatch spriteBatch,
                            Microsoft.Xna.Framework.Graphics.SpriteFont font,
                            VikingXNA.IScene scene)
        {
            double fontSizeInScreenPixels = ScaleForMagnification(this.FontSize, scene);

            if (this.ScaleFontWithScene && IsLabelTooSmallToSee(fontSizeInScreenPixels / scene.Viewport.Height))
                return;

            if (spriteBatch is null)
                throw new ArgumentNullException(nameof(spriteBatch));

            //Update our font, will clear the measurements if the font has changed.
            this.font = font ?? throw new ArgumentNullException(nameof(font));
            //Scale is used to adjust for the magnification factor of the viewer.  Otherwise text would remain at constant size regardless of mag factor.
            //offsets must be multiplied by scale before use
            double FontScaleForVolume = ScaleFontSizeToVolume(font, this.FontSize);

            if (!_IsMeasured)////!_IsMeasured)
            {
                MeasureLabel();
            }

            if (this._Rows is null || this._Rows.Length == 0)
                return;

            float capFactor = this.ScaleFontWithScene ? ScreenCapFactor(fontSizeInScreenPixels, scene.Viewport.Height) : 1f;

            if (this.Rotation != 0)
            {
                float rotatedFontScale = this.ScaleFontWithScene ? (float)ScaleForMagnification(FontScaleForVolume, scene) * capFactor : (float)FontScaleForVolume;
                DrawRotated(spriteBatch, font, scene, rotatedFontScale);
                return;
            }

            //Vector3 LocationCenterScreenPosition_v3 = scene.Viewport.Project(Position.ToXNAVector3(0), scene.Projection, scene.View, scene.World);
            Geometry.Rectangle bounds = BoundingRect;
            // A capped label shrinks about its anchor point, so its corner moves toward Position by the same factor.
            Geometry.Vector2 upperLeft = Position + ((bounds.UpperLeft - Position) * capFactor);
            Vector3 LocationCenterScreenPosition_v3 = scene.Viewport.Project(upperLeft.ToXNAVector3(0), scene.Projection, scene.View, scene.World);
            Vector2 LocationCenterScreenPosition = new(LocationCenterScreenPosition_v3.X, LocationCenterScreenPosition_v3.Y);

            //scene.WorldToScreen(this.Position).ToXNAVector2();

            float fontScale = this.ScaleFontWithScene ? (float)ScaleForMagnification(FontScaleForVolume, scene) * capFactor : (float)FontScaleForVolume;

            float LineStep = (float)font.LineSpacing * fontScale;  //How much do we increment Y to move down a line?
            float yOffset = -((float)font.LineSpacing) * fontScale;  //What is the offset to draw the line at the correct position?  We have to draw below label if it exists
                                                                     //However we only need to drop half a line since the label straddles the center

            Vector2 max_row_size = new(_RowMeasurements.Max(r => r.X), _RowMeasurements.Max(r => r.Y));

            for (int iRow = 0; iRow < _Rows.Length; iRow++)
            {
                Vector2 DrawPosition = LocationCenterScreenPosition;

                //DrawPosition = AdjustPositionForHorzAlignment(DrawPosition, _RowMeasurements[iRow]);
                //DrawPosition = AdjustPositionForVertAlignment(DrawPosition, _RowMeasurements[iRow]);
                DrawPosition.Y += LineStep * iRow;
                Vector2 origin = AlignmentAdjustmentForRow(_RowMeasurements[iRow], bounds, max_row_size, Alignment);

                //The string is centered on the drawing position, instead of starting at the top left
                DrawRow(spriteBatch, font, _Rows[iRow], DrawPosition, origin, fontScale);
            }
        }

        /// <summary>
        /// Draws the rows along <see cref="Rotation"/>, stacked across it and centred on <see cref="Position"/>. The screen
        /// angle comes from projecting a step along the world direction, so a rotated camera turns the text with the scene.
        /// Text is kept reading left to right; vertical text reads bottom to top.
        /// </summary>
        private void DrawRotated(SpriteBatch spriteBatch, SpriteFont font, VikingXNA.IScene scene, float fontScale)
        {
            Geometry.Vector2 step = new Geometry.Vector2(Math.Cos(Rotation), Math.Sin(Rotation)) * Math.Max(FontSize, 1e-6);
            Vector3 center3 = scene.Viewport.Project(Position.ToXNAVector3(0), scene.Projection, scene.View, scene.World);
            Vector3 ahead3 = scene.Viewport.Project((Position + step).ToXNAVector3(0), scene.Projection, scene.View, scene.World);
            Vector2 center = new(center3.X, center3.Y);

            // Screen Y points down, so this angle turns clockwise like SpriteBatch rotation
            double angle = Math.Atan2(ahead3.Y - center3.Y, ahead3.X - center3.X);
            double cos = Math.Cos(angle), sin = Math.Sin(angle);
            const double vertical = 1e-3;
            if (cos < -vertical || (Math.Abs(cos) <= vertical && sin > 0))
            {
                angle += Math.PI;
                cos = -cos;
                sin = -sin;
            }

            Vector2 down = new((float)-sin, (float)cos);
            float lineStep = font.LineSpacing * fontScale;
            float firstOffset = (lineStep - (lineStep * _Rows.Length)) / 2.0f;
            for (int iRow = 0; iRow < _Rows.Length; iRow++)
            {
                Vector2 rowCenter = center + (down * (firstOffset + (lineStep * iRow)));
                Vector2 origin = new(_RowMeasurements[iRow].X / 2.0f, font.LineSpacing / 2.0f);
                DrawRow(spriteBatch, font, _Rows[iRow], rowCenter, origin, fontScale, (float)angle);
            }
        }


        public void DrawBatch(GraphicsDevice device, IScene scene, OverlayStyle Overlay, IRenderable[] items)
        {
            var fontData = DeviceFontStore.TryGet(device);
            LabelView.Draw(fontData.SpriteBatch, fontData.Font, scene, [.. items.Select(i => i as LabelView).Where(i => i != null)]);
        }

        public void Draw(GraphicsDevice device, IScene scene, OverlayStyle Overlay)
        {
            var fontData = DeviceFontStore.TryGet(device);
            LabelView.Draw(fontData.SpriteBatch, fontData.Font, scene, [this]);
        }
    }
}
