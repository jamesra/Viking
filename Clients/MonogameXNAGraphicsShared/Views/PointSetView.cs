using Geometry;
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using VikingXNA;
using Microsoft.Xna.Framework.Graphics;
using Vector2 = Microsoft.Xna.Framework.Vector2;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace VikingXNAGraphics
{
    [Flags]
    public enum PointLabelType
    {
        NONE = 0b0000_0000,
        INDEX = 0b0000_0001, //The index of the point in the collection
        POSITION = 0b0000_0010 //The position of the point
    }

    /// <summary>
    /// Draw a collection of points, optionally labeling by position, index, or both
    /// </summary>
    public class PointSetView : IColorView, IRenderable
    {
        private ICollection<Geometry.Vector2> _Points = [];
        private Color _Color;

        public ICollection<Geometry.Vector2> Points
        {
            get => _Points;
            set
            {
                if (_Points is INotifyCollectionChanged collection)
                {
                    collection.CollectionChanged -= this.OnCollectionChanged;
                }

                _Points = value;
                collection = _Points as INotifyCollectionChanged;
                if (collection != null)
                {
                    collection.CollectionChanged += this.OnCollectionChanged;
                }

                UpdateViews();
            }
        }

        public Color Color
        {
            get => _Color;

            set
            {
                _Color = value;
                OnColorChanged();
            }
        }

        public float Alpha
        {
            get => _Color.GetAlpha();

            set
            {
                _Color = _Color.SetAlpha(value);
                OnColorChanged();
            }
        }

        public CircleView[] PointViews = [];
        public LabelView[] LabelViews = [];
        private double _PointRadius = 1.0;

        private PointLabelType _LabelType = PointLabelType.NONE;
        public PointLabelType LabelType
        {
            get => _LabelType;
            set
            {
                _LabelType = value;
                UpdateViews();
            }
        }

        public bool LabelIndex
        {
            get => (_LabelType & PointLabelType.INDEX) > 0;
            set
            {
                LabelType = value ? _LabelType | PointLabelType.INDEX : _LabelType & ~PointLabelType.INDEX;

            }
        }

        public bool LabelPosition
        {
            get => (_LabelType & PointLabelType.POSITION) > 0;
            set
            {
                LabelType = value ? _LabelType | PointLabelType.POSITION : _LabelType & ~PointLabelType.POSITION;

            }
        }

        private Color _LabelColor = Color.Black;

        public Color LabelColor
        {
            get => _LabelColor;

            set
            {
                _LabelColor = value;
                UpdateViews();
            }
        }


        public double PointRadius
        {
            get => _PointRadius;
            set
            {
                _PointRadius = value;
                UpdateViews();
            }
        }

        /// <summary>
        /// When true each point is a <see cref="RingCircleView"/>: a dark ring over the outer quarter of the radius
        /// fading to clear, drawn by a procedural shader instead of a flat disc. Needs no texture, but the host must
        /// have loaded <see cref="OverlayShaderEffect"/>. Takes effect on the next <see cref="UpdateViews"/>.
        /// </summary>
        public bool UseBorderedCircles { get; set; }

        /// <summary>
        /// Text drawn centred on every point when no index or position label is shown, e.g. "+" for foreground and "−" for
        /// background segmentation prompts, so the two kinds differ by shape as well as colour (colour-blind readers).
        /// </summary>
        public string PointGlyph { get; set; }

        public PointSetView(double defaultRadius = 1.0) : this(Color.Gold, defaultRadius)
        {
        }

        public PointSetView(Color defaultColor, double defaultRadius = 1.0)
        {
            Color = defaultColor;
            _PointRadius = defaultRadius;
        }

        /// <summary>
        /// <see cref="Color"/> or <see cref="Alpha"/> changed. Recolours the existing point circles and rebuilds only when
        /// they no longer match the points: an animated alpha (the segmentation prompt pulse) sets it every frame.
        /// </summary>
        private void OnColorChanged()
        {
            if (Points is null || PointViews is null || PointViews.Length == 0 || PointViews.Length != Points.Count)
            {
                UpdateViews();
                return;
            }

            foreach (CircleView view in PointViews)
                view.Color = Color;
        }

        private void OnCollectionChanged(object sender, NotifyCollectionChangedEventArgs e) => UpdateViews();

        public void UpdateViews()
        {
            if (Points is null)
            {
                PointViews = [];
                LabelViews = [];
                return;
            }

            PointViews = UseBorderedCircles
                ? [.. Points.Select(p => (CircleView)new RingCircleView(new Circle(p, PointRadius), Color))]
                : [.. Points.Select(p => new CircleView(new Circle(p, PointRadius), Color))];
            Geometry.Vector2[] point_array = [.. Points];

            if (!LabelIndex && !LabelPosition)
            {
                // A glyph on every point ("+", "−") so point kinds differ by shape, not only colour.
                LabelViews = string.IsNullOrEmpty(PointGlyph)
                    ? null
                    : [.. point_array.Select(p => new LabelView(PointGlyph, p, Color.White, fontSize: this.PointRadius * 2))];
                return;
            }
                //Figure out if we have duplicate points and offset labels as needed
                QuadTree<int> DuplicatePointsAddedCount = new(); //Track the number of times we've hit a specific duplicate point and move the label accordingly
            List<Geometry.Vector2> KnownPoints = [];
            foreach (Geometry.Vector2 p in point_array)
            {
                if (KnownPoints.Contains(p))
                {
                    if (DuplicatePointsAddedCount.TryGetValue(p, out var count))
                        DuplicatePointsAddedCount[p] = count + 1; //Increment the count
                    else
                    {
                        DuplicatePointsAddedCount.Add(p, 0); //Set the counter to 0 for when we use it later
                    }

                }
                else
                {
                    KnownPoints.Add(p);
                }
            }

            if (LabelIndex && !LabelPosition)
            {
                LabelViews = [.. point_array.Select((p, i) => new LabelView(i.ToString(), p, fontSize: this.PointRadius * 2))];
            }
            else if(LabelPosition)
            {
                LabelViews = !LabelIndex && LabelPosition
                    ? [.. point_array.Select(p => new LabelView(p.ToLabel(), p, fontSize: this.PointRadius * 2))]
                    : [.. point_array.Select((p, i) => new LabelView(i.ToString() + "\n" + p.ToLabel(), p, fontSize: this.PointRadius * 2))];
            }
            else
            {
                throw new ArgumentException("Cannot label index and position");
            }

            if (LabelViews != null)
            {
                for (int i = 0; i < LabelViews.Length; i++)
                {
                    LabelView label = LabelViews[i];
                    label.FontSize = this.PointRadius * 2.0;
                    label.Color = this.LabelColor;

                    if (DuplicatePointsAddedCount.TryGetValue(point_array[i], out var count))
                    {
                        //label.Position = label.Position + new Geometry.Vector2(0,PointRadius * (DuplicatePointsAddedCount[point_array[i]]-1));

                        //label.Position = label.Position + label.
                        string prepended_newlines = "";
                        for (int iLine = 0; iLine < count; iLine++)
                            prepended_newlines += "|\n\r";

                        label.Text = prepended_newlines + label.Text; //Prepend a line
                    }
                }
            }
        }

        public void DrawBatch(GraphicsDevice device, IScene scene, OverlayStyle Overlay, IRenderable[] items) => throw new NotImplementedException();

        public void Draw(GraphicsDevice device, IScene scene, OverlayStyle overlayStyle)
        {
            if (PointViews != null)
            {
                CircleView.Draw(device, scene, overlayStyle, PointViews);
            }

            if (LabelViews != null)
            {
                var fontData = DeviceFontStore.TryGet(device);
                LabelView.Draw(fontData.SpriteBatch, fontData.Font, scene, LabelViews);
            }
        }
    }
}
