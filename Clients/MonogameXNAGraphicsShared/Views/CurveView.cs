using Geometry;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using VikingXNA;
using Vector2 = Microsoft.Xna.Framework.Vector2;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace VikingXNAGraphics
{
    /// <summary>
    /// Draws a closed curve through the control points using Catmull-rom
    /// </summary>
    public class CurveView : IColorView, IRenderable
    {
        public LineStyle Style;

        private readonly CurveViewControlPoints _CurveControlPoints;

        private Texture2D _ControlPointTexture;
        public Texture2D ControlPointTexture
        {
            get => _ControlPointTexture;
            set => _ControlPointTexture = value;
        }

        /// <summary>
        /// Even in a closed curve the control points are not looped, the first and last control points should be different
        /// </summary>
        public Geometry.Vector2[] ControlPoints
        {
            get => _CurveControlPoints.ControlPoints;
            set
            {
                _CurveControlPoints.ControlPoints = value;
                UpdateViews();
            }
        }

        public void SetPoint(int i, Geometry.Vector2 value)
        {
            _CurveControlPoints.SetPoint(i, value);
            UpdateViews();
        }

        private Geometry.Vector2[] CurvePoints => _CurveControlPoints.CurvePoints;

        private RoundCurve.RoundCurve Curve;

        private CircleView[] ControlPointViews;

        public bool ShowControlPoints;

        private double _LineWidth;

        public double LineWidth
        {
            get => _LineWidth;
            set
            {
                if (_LineWidth != value)
                {
                    _LineWidth = value;
                    UpdateViews();
                }
            }
        }

        private double? _ControlPointRadius;

        public double? ControlPointRadius
        {
            get => _ControlPointRadius;
            set
            {
                if (_ControlPointRadius != value)
                {
                    _ControlPointRadius = value;
                    UpdateViews();
                }
            }
        }

        private Color _Color;
        private Color _HSLColor;

        public Color Color
        {
            get => _Color;
            set
            {
                _Color = value;
                _HSLColor = value.ConvertToHCL();
                foreach (CircleView cpv in ControlPointViews)
                {
                    cpv.Color = value;
                }
            }
        }

        public float Alpha
        {
            get => _Color.GetAlpha();
            set => Color = _Color.SetAlpha(value);
        }

        public uint NumInterpolations
        {
            get => _CurveControlPoints.NumInterpolations;
            set
            {
                if (_CurveControlPoints.NumInterpolations != value)
                {
                    _CurveControlPoints.NumInterpolations = value;
                    UpdateViews();
                }
            }
        }

        /// <summary>
        /// True if we should close the curve if we have enough points
        /// </summary>
        public bool TryCloseCurve
        {
            get => _CurveControlPoints.TryCloseCurve;
            set
            {
                if (_CurveControlPoints.TryCloseCurve != value)
                {
                    _CurveControlPoints.TryCloseCurve = value;
                    UpdateViews();
                }
            }
        }

        public CurveView(ICollection<Geometry.Vector2> controlPoints, Microsoft.Xna.Framework.Color color, bool TryToClose, uint numInterpolations = 5,
                         Texture2D texture = null, double lineWidth = 16.0, double? controlPointRadius = null, LineStyle lineStyle = LineStyle.Standard, bool ShowControlPoints = true)
        {
            this._CurveControlPoints = new CurveViewControlPoints(controlPoints, numInterpolations, TryToClose);
            this._Color = color;
            this._HSLColor = color.ConvertToHCL();
            this.Style = lineStyle;
            this._ControlPointTexture = texture;
            this._LineWidth = lineWidth;
            this.ShowControlPoints = ShowControlPoints;
            this.ControlPointRadius = !controlPointRadius.HasValue ? (double?)0 : controlPointRadius.Value;

            UpdateViews();
        }

        private void UpdateViews()
        {
            this.ControlPointViews = CreateControlPointViews(this.ControlPoints, this.ControlPointRadius, this.Color, null);
            this.Curve = CreateCurveView([.. this.CurvePoints], this.LineWidth, this.Color, _CurveControlPoints.TryCloseCurve);
        }

        private static CircleView[] CreateControlPointViews(ICollection<Geometry.Vector2> ControlPoints, double? Radius, Microsoft.Xna.Framework.Color color, Texture2D texture)
        {
            if (Radius.HasValue)
            {
                if (texture != null)
                    return [.. ControlPoints.Select(cp => new TextureCircleView(texture, new Circle(cp, Radius.Value), color))];
                else
                    return [.. ControlPoints.Select(cp => new CircleView(new Circle(cp, Radius.Value), color))];
            }
            else
            {
                return [];
            }
        }




        private static RoundCurve.RoundCurve CreateCurveView(Geometry.Vector2[] CurvePoints, double LineWidth, Color color, bool Closed) => new RoundCurve.RoundCurve(CurvePoints, Closed);


        /// <summary>
        /// Fetch the control point color to use for a line
        /// </summary>
        /// <param name="color"></param>
        /// <returns></returns>
        private static Microsoft.Xna.Framework.Color ControlPointColor(Microsoft.Xna.Framework.Color color) => new Microsoft.Xna.Framework.Color(255 - (int)color.R, 255 - (int)color.G, 255 - (int)color.B, (int)color.A / 2f);//return color;

        public static void Draw(GraphicsDevice device, VikingXNA.Scene scene,
                                RoundCurve.CurveManager CurveManager,
                                BasicEffect basicEffect,
                                Geometry.Vector2[] ControlPoints, uint NumInterpolations,
                                bool IsClosed, Microsoft.Xna.Framework.Color Color,
                                double LineWidth = 16.0)
        {
            CurveViewControlPoints curvePoints = new(ControlPoints, NumInterpolations, IsClosed);
            Draw(device, scene, CurveManager, basicEffect, ControlPoints, curvePoints.CurvePoints, IsClosed, Color, LineWidth);
        }

        public static void Draw(GraphicsDevice device, VikingXNA.Scene scene, RoundCurve.CurveManager CurveManager,
                                BasicEffect basicEffect,
                                Geometry.Vector2[] ControlPoints, Geometry.Vector2[] CurvePoints, bool Closed,
                                Microsoft.Xna.Framework.Color Color, double LineWidth = 16.0)
        {
            Microsoft.Xna.Framework.Color pointColor = ControlPointColor(Color);
            //GlobalPrimitives.DrawPoints(LineManager, basicEffect, ControlPoints.ToList(), LineWidth, pointColor); 

            foreach (Geometry.Vector2 cp in ControlPoints)
            {
                GlobalPrimitives.DrawCircle(device, basicEffect, cp, LineWidth / 2.0, pointColor);
            }

            RoundCurve.RoundCurve curve = new(CurvePoints, Closed);
            CurveManager.Draw(curve, (float)LineWidth / 2.0f, Color, scene.ViewProj, 0, "Standard");
        }

        public static void Draw(Microsoft.Xna.Framework.Graphics.GraphicsDevice device,
                          VikingXNA.Scene scene,
                          RoundCurve.CurveManager curveManager,
                          Microsoft.Xna.Framework.Graphics.BasicEffect basicEffect,
                          OverlayShaderEffect overlayEffect,
                          float time,
                          CurveView[] listToDraw)
        {
            if (Array.Exists(listToDraw, cv => cv.ShowControlPoints && cv.ControlPointViews is { Length: > 0 }))
                CircleView.Draw(device, scene, OverlayStyle.Luma, [.. listToDraw.Where(cv => cv.ShowControlPoints).SelectMany(cv => cv.ControlPointViews)]);

            int OriginalStencilValue = DeviceStateManager.GetDepthStencilValue(device);
            CompareFunction originalStencilFunction = device.DepthStencilState.StencilFunction;

            DeviceStateManager.SetDepthStencilValue(device, OriginalStencilValue - 1, originalStencilFunction); //Annotation overlay renders twice, so this needs to be greaterequal for second pass

            Matrix ViewProj = scene.Camera.View * scene.Projection;

            var renderGroups = listToDraw.Where(cv => cv != null).GroupBy(cv => new { color = curveManager.UseHSLColor ? cv._HSLColor : cv.Color, style = cv.Style, width = cv.LineWidth });
            foreach (var renderGroup in renderGroups)
            {
                curveManager.Draw(renderGroup.Select(cv => cv.Curve),
                            (float)(renderGroup.Key.width / 2.0),
                                  renderGroup.Key.color,
                                  ViewProj,
                                  time,
                                  renderGroup.Key.style.Name());
            }

            DeviceStateManager.SetDepthStencilValue(device, OriginalStencilValue, originalStencilFunction);
        }


        public static void Draw(Microsoft.Xna.Framework.Graphics.GraphicsDevice device,
                          VikingXNA.IScene scene,
                          OverlayStyle overlayStyle,
                          float time,
                          CurveView[] listToDraw)
        {
            if (Array.Exists(listToDraw, cv => cv.ShowControlPoints && cv.ControlPointViews is { Length: > 0 }))
                CircleView.Draw(device, scene, overlayStyle, [.. listToDraw.Where(cv => cv.ShowControlPoints).SelectMany(cv => cv.ControlPointViews)]);

            int OriginalStencilValue = DeviceStateManager.GetDepthStencilValue(device);
            CompareFunction originalStencilFunction = device.DepthStencilState.StencilFunction;

            DeviceStateManager.SetDepthStencilValue(device, OriginalStencilValue - 1, originalStencilFunction); //Annotation overlay renders twice, so this needs to be greaterequal for second pass

            Matrix ViewProj = scene.ViewProj;

            RoundCurve.CurveManager curveManager = overlayStyle.GetCurveManager(device);

            var renderGroups = listToDraw.Where(cv => cv != null).GroupBy(cv => new { color = curveManager.UseHSLColor ? cv._HSLColor : cv.Color, style = cv.Style, width = cv.LineWidth });
            foreach (var renderGroup in renderGroups)
            {
                curveManager.Draw(renderGroup.Select(cv => cv.Curve),
                            (float)(renderGroup.Key.width / 2.0),
                                  renderGroup.Key.color,
                                  ViewProj,
                                  time,
                                  renderGroup.Key.style.Name());
            }

            DeviceStateManager.SetDepthStencilValue(device, OriginalStencilValue, originalStencilFunction);
        }


        public void Draw(Microsoft.Xna.Framework.Graphics.GraphicsDevice device, RoundLineCode.RoundLineManager LineManager, VikingXNA.Scene scene, Microsoft.Xna.Framework.Graphics.BasicEffect basicEffect)
        {
            Microsoft.Xna.Framework.Color pointColor = ControlPointColor(Color);
            //GlobalPrimitives.DrawPoints(LineManager, basicEffect, ControlPoints, LineWidth, pointColor);

            if (this.ControlPointRadius.HasValue)
            {
                foreach (Geometry.Vector2 cp in ControlPoints)
                {
                    GlobalPrimitives.DrawCircle(device, basicEffect, cp, LineWidth, pointColor);
                }
            }

            GlobalPrimitives.DrawPolyline(LineManager, basicEffect, CurvePoints, this.LineWidth, this.Color);
        }

        public bool ReceiveWeakEvent(Type managerType, object sender, EventArgs e)
        {
            if (sender is null)
                throw new ArgumentNullException(nameof(sender));

            if (e is NotifyCollectionChangedEventArgs CollectionChangeArgs)
            {
                UpdateViews();
                return true;
            }

            return false;
        }

        public void DrawBatch(GraphicsDevice device, IScene scene, OverlayStyle Overlay, IRenderable[] items)
        {
            Draw(device,
                 scene,
                 Overlay,
                 VikingXNAGraphics.AnimationClock.Phase,
                 [.. items.Select(i => i as CurveView).Where(i => i != null)]);
        }

        public void Draw(GraphicsDevice device, IScene scene, OverlayStyle Overlay)
        {
            Draw(device,
                 scene,
                 Overlay,
                 VikingXNAGraphics.AnimationClock.Phase,
                 [this]);
        }
    }
}
