using Geometry;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Forms;
using Viking.Common;
using Viking.UI;
using Viking.UI.Controls;
using VikingXNA;
using VikingXNAGraphics;
using VikingXNAGraphics.Controls;
using Vector2 = Microsoft.Xna.Framework.Vector2;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace WebAnnotation.UI.Commands
{
    /// <summary>
    /// Presents the drawn shape and a cancel button.  User either accepts or rejects the shape.
    /// </summary> bb bb                                                                                                                                                                                                                                           
    public class ShapeConfirmationCommand : Viking.UI.Commands.Command, IHelp
    {
        /// <summary>Shown after "Active command" in the help window.</summary>
        public override string Purpose => "Confirm shape";

        /// <summary>Click or touch a button to choose it, or the cancel button; then the keys.</summary>
        public HelpEntry[] Help =>
        [
            new("Choose", HelpModifiers.None, [HelpInput.LeftClick, HelpInput.PenContact], "on a button"),
            .. KeyHelp,
        ];

        private readonly IShape2D? VolumeShape = null;

        //Shapes the user can click to confirm
        private PositionColorMeshModel? DrawnShape2D = null;  //Shape to draw for filled 2D shapes, Polygons, circles, etc...
        private PolyLineView? DrawnShape1D = null;            //Shape to draw for 1D shapes or open 2D shapes, lines, closed curves, etc...
        private CircleView? circleView = null;
        private readonly double Width;  //Line width for line types

        /// <summary>
        /// Button user can click to cancel
        /// </summary>
        private CircularButton? CancelButton = null;
        private Color ShapeColor = Color.Green;
        private readonly List<CircularButton> Buttons = [];

        public delegate void OnCommandSuccess();

        private readonly OnCommandSuccess? SuccessCallback = null;

        /// <summary>
        /// Fraction of the total shape area a button should occupy by default
        /// </summary>
        private readonly double CircleAreaScalar = 10;

        public ShapeConfirmationCommand(SectionViewerControl parent, IShape2D volume_shape, double width = 16.0, OnCommandSuccess? success_callback = null) : base(parent)
        {
            VolumeShape = volume_shape;
            Width = width;
            SuccessCallback = success_callback;

            UpdateViews();
            AppendCancelButton();
            LayoutButtons();
        }

        private double GetButtonRadius(IShape2D shape, double CircleAreaFraction)
        {
            CircleAreaFraction = CircleAreaFraction > Buttons.Count ? CircleAreaFraction : Buttons.Count + 1;
            return Math.Sqrt((shape.BoundingBox.Area / CircleAreaFraction) / Math.PI);
        }

        /// <summary>
        /// Starting at the top left we layout everything but the cancel button
        /// </summary>
        private void LayoutButtons()
        {
            Geometry.Vector2 Origin = VolumeShape.BoundingBox.UpperLeft;

            double Radius = GetButtonRadius(VolumeShape, CircleAreaScalar);
            Origin = Origin - new Geometry.Vector2(Radius, Radius);

            //Place everything but the cancel button, which is the last button in the list.  The cancel button
            //is positioned at creation time
            for (int i = 0; i < Buttons.Count - 1; i++)
            {
                Geometry.Vector2 position = Origin + new Geometry.Vector2(i * (Radius * 2), 0);
                Buttons[i].Circle = new Circle(position, Radius);
            }
        }

        /// <summary>
        /// Create the cancel button
        /// </summary>
        private void AppendCancelButton()
        {
            Geometry.Vector2 ButtonCenter = VolumeShape.BoundingBox.UpperRight;
            double CancelCircleRadius = GetButtonRadius(VolumeShape, CircleAreaScalar);
            ButtonCenter = ButtonCenter - new Geometry.Vector2(CancelCircleRadius, CancelCircleRadius);
            Circle ButtonCircle = new(ButtonCenter, CancelCircleRadius);

            //CancelView = new CircularButton(ButtonCircle, Color.Magenta);
            CancelButton = new CircularButton(ButtonCircle, Color.Magenta);

            Buttons.Add(CancelButton);
        }

        /// <summary>
        /// Create the visuals for the shapes
        /// </summary>
        private void UpdateViews()
        {
            switch (VolumeShape.ShapeType)
            {
                case ShapeType2D.Circle:
                    circleView = new CircleView((Circle)VolumeShape, ShapeColor);
                    break;

                case ShapeType2D.Polygon:
                    DrawnShape2D = TriangleNetExtensions.CreateMeshForPolygon2D((Polygon)VolumeShape, ShapeColor.ConvertToHCL());
                    break;

                case ShapeType2D.Point:
                    throw new NotImplementedException();

                case ShapeType2D.Polyline:
                    DrawnShape1D = new PolyLineView(ShapeColor, null, Width, LineStyle.Standard);
                    break;
            }
        }

        public override void OnActivate() => base.OnActivate();

        public override void OnDraw(GraphicsDevice graphicsDevice, Scene scene, BasicEffect basicEffect)
        {
            /*if (CancelView != null)
            {
                CircleView.Draw(graphicsDevice, scene, Parent.basicEffect, Parent.AnnotationOverlayEffect, new CircleView[] { CancelView });
            }

            if (circleView != null)
            {
                CircleView.Draw(graphicsDevice, scene, Parent.basicEffect, Parent.AnnotationOverlayEffect, new CircleView[] { circleView });
            }
            */

            CircleView.Draw(graphicsDevice, scene, OverlayStyle.Alpha, [.. Buttons.Select(b => b.circleView)]);
            PenButtonStyle.DrawHoverGlows(graphicsDevice, scene, Parent.ButtonLayer, Buttons);

            if (DrawnShape2D != null)
            {
                float originalInputLumaAlpha = Parent.PolygonOverlayEffect.InputLumaAlphaValue;
                Parent.PolygonOverlayEffect.InputLumaAlphaValue = 0.5f;

                MeshView<Microsoft.Xna.Framework.Graphics.VertexPositionColor>.Draw(graphicsDevice, scene, Parent.PolygonOverlayEffect, cullmode: CullMode.None, meshmodels: new PositionColorMeshModel[] { DrawnShape2D });
                Parent.PolygonOverlayEffect.InputLumaAlphaValue = originalInputLumaAlpha;
            }

            if (DrawnShape1D != null)
            {
                PolyLineView.Draw(graphicsDevice, scene, OverlayStyle.Alpha, [DrawnShape1D]);
            }

            base.OnDraw(graphicsDevice, scene, basicEffect);
        }

        public override void Redo() => base.Redo();

        public override string ToString() => base.ToString();

        public override void Undo() => base.Undo();

        protected override void Execute()
        {
            if (SuccessCallback != null)
            {
                SuccessCallback();
            }

            base.Execute();
        }


        protected override void OnCameraChanged(object sender, PropertyChangedEventArgs e) => base.OnCameraChanged(sender, e);

        protected override void OnDeactivate() => base.OnDeactivate();

        protected override void OnKeyDown(object sender, KeyEventArgs e) => base.OnKeyDown(sender, e);

        protected override void OnKeyPress(object sender, KeyPressEventArgs e) => base.OnKeyPress(sender, e);

        protected override void OnKeyUp(object sender, KeyEventArgs e) => base.OnKeyUp(sender, e);

        protected override void OnMouseClick(object sender, MouseEventArgs e) => base.OnMouseClick(sender, e);

        protected override void OnMouseDoubleClick(object sender, MouseEventArgs e) => base.OnMouseDoubleClick(sender, e);

        /// <summary>
        /// The buttons, the last laid out (drawn on top) first; the viewer's button layer presses them before any handler
        /// here runs, so the rest of a fast double-click never reaches what lies under them.
        /// </summary>
        public override CanvasButton? ButtonAt(int x, int y)
        {
            Geometry.Vector2 WorldPosition = Parent.ScreenToWorld(x, y);
            List<IClickable> hit = CanvasButtonClicks.ButtonsAt(Buttons, WorldPosition);
            if (hit.Count == 0)
                return null;

            return new CanvasButton(press =>
            {
                foreach (IClickable button in hit)
                {
                    if (CanvasButtonClicks.Click(button, WorldPosition, press))
                    {
                        Deactivated = true;
                        return;
                    }
                }
            })
            { HoverKey = hit[0] };
        }

        protected override void OnMouseDown(object sender, MouseEventArgs e) => base.OnMouseDown(sender, e);

        protected override void OnMouseEnter(object sender, EventArgs e) => base.OnMouseEnter(sender, e);

        protected override void OnMouseHover(object sender, EventArgs e) => base.OnMouseHover(sender, e);

        protected override void OnMouseLeave(object sender, EventArgs e) => base.OnMouseLeave(sender, e);

        protected override void OnMouseMove(object sender, MouseEventArgs e) => base.OnMouseMove(sender, e);

        protected override void OnMouseUp(object sender, MouseEventArgs e) => base.OnMouseUp(sender, e);

        protected override void OnMouseWheel(object sender, MouseEventArgs e) => base.OnMouseWheel(sender, e);

        protected override void OnPenContact(object sender, PenEventArgs e) => base.OnPenContact(sender, e);

        protected override void OnPenEnterRange(object sender, PenEventArgs e) => base.OnPenEnterRange(sender, e);

        protected override void OnPenLeaveContact(object sender, PenEventArgs e) => base.OnPenLeaveContact(sender, e);

        protected override void OnPenLeaveRange(object sender, PenEventArgs e) => base.OnPenLeaveRange(sender, e);

        protected override void OnPenMove(object sender, PenEventArgs e) => base.OnPenMove(sender, e);

        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e) => base.OnPropertyChanged(e);

        protected override bool ShouldSerializeProperty(DependencyProperty dp) => base.ShouldSerializeProperty(dp);
    }
}
