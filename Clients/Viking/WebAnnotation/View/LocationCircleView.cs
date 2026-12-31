using Geometry;
using Microsoft.SqlServer.Types;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SqlGeometryUtils;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Viking.VolumeModel;
using VikingXNA;
using VikingXNAGraphics;
using WebAnnotation.UI;
using WebAnnotation.UI.Actions;
using WebAnnotationModel;
using Vector2 = Microsoft.Xna.Framework.Vector2;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace WebAnnotation.View
{
    /// <summary>
    /// Base of the views drawn as a volume circle: circles and points on the viewed section, and the markers of every
    /// location on an adjacent section. The circle comes from <see cref="LocationVolumeGeometry"/>; these views never map.
    /// </summary>
    internal abstract class LocationCircleViewBase(LocationObj obj) : LocationCanvasView(obj), ILabelView
    {
        /// <summary>The radius of <see cref="VolumeCircle"/>, the circle drawn and hit-tested.</summary>
        public double Radius => VolumeCircle.Radius;

        private SqlGeometry? _VolumeShape = null;
        public override SqlGeometry VolumeShapeAsRendered
        {
            get
            {
                _VolumeShape ??= VolumeCircle.ToSqlGeometry(Z);
                return _VolumeShape;
            }
        }

        /// <summary>The circle as drawn and hit-tested in volume space.</summary>
        public abstract Circle VolumeCircle { get; }

        public override Geometry.Rectangle BoundingBox => VolumeCircle.BoundingBox;

        /// <summary>
        /// True if the point is on or inside the circle
        /// </summary>
        /// <param name="Position"></param>
        /// <returns></returns>
        public override bool Contains(Geometry.Vector2 Position) => VolumeCircle.Covers(Position);

        /// <summary>
        /// True if the point is on or inside the circle
        /// </summary>
        /// <param name="Position"></param>
        /// <returns></returns>
        public override bool Intersects(LineSegment line) => VolumeCircle.Intersects(line);

        public override bool Intersects(SqlGeometry shape)
        {
            ///If it is a circle, use the fast comparison
            switch (shape.GeometryType())
            {
                case SupportedGeometryType.CURVEPOLYGON:
                    Circle circle = shape.ToCircle();
                    return VolumeCircle.Intersects(circle);
                case SupportedGeometryType.POINT:
                    Geometry.Vector2 point = new(shape.STX.Value, shape.STY.Value);
                    return VolumeCircle.Covers(point);
                default:
                    return VolumeShapeAsRendered.STIntersects(shape).IsTrue;
            }
        }

        /// <summary>
        /// Distance to the nearest point on circle if outside, otherwise zero
        /// </summary>
        /// <param name="Position"></param>
        /// <returns></returns>
        public override double Distance(Geometry.Vector2 Position) => VolumeCircle.Distance(Position);

        public override double DistanceFromCenterNormalized(Geometry.Vector2 Position) => Geometry.Vector2.Distance(Position, VolumeCircle.Center) / Radius;

        public double DistanceToCenter(Geometry.Vector2 Position) => Geometry.Vector2.Distance(Position, VolumeCircle.Center);


        public abstract void DrawLabel(Microsoft.Xna.Framework.Graphics.SpriteBatch spriteBatch,
                              Microsoft.Xna.Framework.Graphics.SpriteFont font,
                              Scene scene);

        public abstract bool IsLabelVisible(Scene scene);
    }

    internal class AdjacentLocationCircleView : LocationCircleViewBase, IColorView
    {
        public TextureCircleView upCircleView;
        public TextureCircleView downCircleView;
        public StructureCircleLabels structureLabels;

        protected readonly Circle _VolumeCircle;

        public override Circle VolumeCircle => _VolumeCircle;

        private readonly ICollection<long> _OverlappedLinks = [];
        public override ICollection<long> OverlappedLinks
        {
            protected get => _OverlappedLinks;

            set => throw new NotImplementedException();
        }

        /// <summary>
        /// A marker for a location on an adjacent section, drawn as <paramref name="volumeMarker"/>
        /// (<see cref="LocationVolumeGeometry.AdjacentMarker"/>).
        /// </summary>
        public AdjacentLocationCircleView(LocationObj obj, Circle volumeMarker) : base(obj)
        {
            _VolumeCircle = volumeMarker;

            CreateViewObjects();
            CreateLabelObjects();
        }

        public Color Color
        {
            get => upCircleView.Color;

            set
            {
                upCircleView.Color = value;
                downCircleView.Color = value;
            }
        }

        public float Alpha
        {
            get => upCircleView.Alpha;

            set
            {
                upCircleView.Alpha = value;
                downCircleView.Alpha = value;
            }
        }

        private void CreateViewObjects()
        {
            Microsoft.Xna.Framework.Color color = modelObj.Parent is null
                ? Microsoft.Xna.Framework.Color.Gray.SetAlpha(0.5f)
                : ColorForStructure(modelObj.Parent, 0.5f);
            upCircleView = TextureCircleView.CreateUpArrow(_VolumeCircle, color);
            downCircleView = TextureCircleView.CreateDownArrow(_VolumeCircle, color);
        }

        private void CreateLabelObjects() => structureLabels = new StructureCircleLabels(modelObj, VolumeCircle, false);

        #region overrides

        public override bool IsVisible(VikingXNA.Scene scene) => !modelObj.IsVerifiedTerminal && upCircleView.IsVisible(scene);

        public override bool IsLabelVisible(VikingXNA.Scene scene) => structureLabels.IsLabelVisible(scene);

        /// <summary>
        /// Unmodified pen contact returns <see cref="LocationAction.NONE"/> so free-draw starts.
        /// Shift or Ctrl still creates a linked location, which is what every pen contact used to do.
        /// Mouse clicks are unchanged.
        /// </summary>
        public override LocationAction GetPenContactActionForPositionOnAnnotation(Geometry.Vector2 WorldPosition, int VisibleSectionNumber, System.Windows.Forms.Keys ModifierKeys, out long LocationID)
        {
            LocationID = ID;
            if (ModifierKeys.ShiftOrCtrlPressed())
            {
                return LocationAction.CREATELINKEDLOCATION;
            }

            return LocationAction.NONE;
        }


        public override LocationAction GetMouseClickActionForPositionOnAnnotation(Geometry.Vector2 WorldPosition, int VisibleSectionNumber, System.Windows.Forms.Keys ModifierKeys, out long LocationID)
        {
            LocationID = ID;

            if (ModifierKeys.ShiftOrCtrlPressed())
            {
                return LocationAction.NONE;
            }

            double distance = DistanceToCenter(WorldPosition);
            if (distance > Radius)
            {
                return LocationAction.NONE;
            }

            return LocationAction.CREATELINKEDLOCATION;
        }

        public override List<IAction> GetPenActionsForShapeAnnotation(Path path, IReadOnlyList<InteractionLogEvent> interaction_log, int VisibleSectionNumber)
        {
            List<IAction> list = [];

            // A loop continues an outline or a circle on the adjacent section as a polygon here (most RC1 locations are
            // circles; the help promises Linked location over the arrow, Docs RC 2026-12-06); an open stroke continues a line.
            if ((path.HasSelfIntersection && (TypeCode.AllowsClosed2DShape() || TypeCode == Viking.AnnotationServiceTypes.Interfaces.LocationType.CIRCLE)) ||
               (path.HasSelfIntersection == false && TypeCode.AllowsOpen2DShape()))
            {
                IVolumeToSectionTransform Transform = WebAnnotation.AnnotationOverlay.CurrentOverlay.Parent.Section.ActiveSectionToVolumeTransform;

                //TODO: Check our location links to make sure the shape does not intersect an existing annotation of the same structure on this section
                IShape2D volume_shape = path.HasSelfIntersection
                    ? new Polygon(path.SimplifiedFirstLoop)
                    : new Polyline(path.SimplifiedPath, false);

                //Null when the stroke reaches past the section's mapped area; offer no linked location then
                CreateNewLinkedLocationAction NewLinkedLocationAction = CreateNewLinkedLocationAction.TryCreate(ID, volume_shape, VisibleSectionNumber, Transform);
                if (NewLinkedLocationAction is not null)
                {
                    list.Add(NewLinkedLocationAction);
                }
            }

            return list;
        }

        public override Viking.Common.HelpEntry[] Help => [
                    Viking.Common.HelpEntry.For(Viking.Common.HelpInput.PenContact, "Start a freehand stroke"),
                    new("Create a linked location on the adjacent section", Viking.Common.HelpModifiers.Shift),
                    new("Create a linked location on the adjacent section", Viking.Common.HelpModifiers.Ctrl),
                    Viking.Common.HelpEntry.Text("A closed loop over this arrow offers Linked location: a new polygon on this section, not a replacement of the other section's circle"),
                    Viking.Common.HelpEntry.For(Viking.Common.HelpInput.LeftDrag, "Create a linked annotation on the adjacent section", where: "on the inscribed arrow"),
                ];

        public static void Draw(GraphicsDevice device,
                          VikingXNA.Scene scene,
                          BasicEffect basicEffect,
                          OverlayShaderEffect overlayEffect,
                          AdjacentLocationCircleView[] listToDraw,
                          int VisibleSectionNumber)
        {
            TextureCircleView[] backgroundCircles = [.. listToDraw.Select(l => l.modelObj.Z < VisibleSectionNumber ? l.downCircleView : l.upCircleView)];
            TextureCircleView.Draw(device, scene, OverlayStyle.Luma, backgroundCircles);
        }

        public override void DrawLabel(Microsoft.Xna.Framework.Graphics.SpriteBatch spriteBatch,
                              Microsoft.Xna.Framework.Graphics.SpriteFont font,
                              VikingXNA.Scene scene) => structureLabels.DrawLabel(spriteBatch, font, scene);

        #endregion 
    }

    internal class LocationCircleView : LocationCircleViewBase, ICanvasViewContainer, IColorView, ILabelView, IOverlappedLinkHost
    {
        protected readonly Circle _VolumeCircle;

        public override Circle VolumeCircle => _VolumeCircle;

        public Color Color
        {
            get => circleView.Color;

            set
            {
                circleView.Color = value;
                OverlappedLinkView?.Color = value;
            }
        }

        public float Alpha
        {
            get => circleView.Alpha;

            set
            {
                if (circleView.Alpha != value)
                {
                    circleView.Alpha = value;
                    OverlappedLinkView?.Alpha = value;
                }
            }
        }

        public CircleView circleView;

        public OverlappedLinkCircleView OverlappedLinkView;

        OverlappedLinkCircleView? IOverlappedLinkHost.OverlappedLinkView => OverlappedLinkView;
        public StructureCircleLabels structureLabels;
        private static readonly float RadiusToResizeCircle = 7.0f / 8.0f;
        private static readonly float RadiusToPenResizeCircle = 1.0f / 8.0f;
        private static readonly float RadiusToLinkCircle = 1.75f / 4.0f;

        /// <summary>A circle or point on the viewed section, drawn as <see cref="LocationVolumeGeometry.Circle"/>.</summary>
        public LocationCircleView(LocationObj obj, LocationVolumeGeometry geometry) : base(obj)
        {
            _VolumeCircle = geometry.Circle ?? throw new ArgumentException($"Location {obj.ID} of type {obj.TypeCode} is not drawn as a circle");

            CreateViewObjects();
            CreateLabelObjects();
        }

        private void CreateViewObjects()
        {
            bool hasParent = modelObj.Parent?.ParentID.HasValue ?? false;
            float opacity = Global.AnnotationSettings.GetOpacityForAnnotationType(modelObj.TypeCode, hasParent);
            Color color = modelObj.Parent is null
                ? Color.Gray.SetAlpha(opacity)
                : ColorForStructure(modelObj.Parent, opacity);
            circleView = new CircleView(_VolumeCircle, color);
        }

        private void CreateLabelObjects() => structureLabels = new StructureCircleLabels(modelObj, VolumeCircle);


        public override ICollection<long> OverlappedLinks
        {
            protected get
            {
                if (OverlappedLinkView is null)
                {
                    return new long[0];
                }

                return OverlappedLinkView.OverlappedLinks;
            }

            set
            {
                if (value is null || value.Count == 0)
                {
                    OverlappedLinkView = null;
                    return;
                }

                OverlappedLinkView = new OverlappedLinkCircleView(circleView.Circle, ID, (int)Z, value)
                {
                    Color = Color
                };

                CreateLabelObjects();
            }
        }


        #region overrides

        public override bool IsVisible(VikingXNA.Scene scene) => circleView.IsVisible(scene) && GetAlphaFadeScalarForScene(scene) > 0;

        public override bool IsLabelVisible(VikingXNA.Scene scene) => structureLabels.IsLabelVisible(scene);

        public override LocationAction GetPenContactActionForPositionOnAnnotation(Geometry.Vector2 WorldPosition, int VisibleSectionNumber, System.Windows.Forms.Keys ModifierKeys, out long LocationID)
        {
            LocationID = ID;

            if (ModifierKeys.ShiftOrCtrlPressed())
            {
                return LocationAction.NONE;
            }

            if (VisibleSectionNumber == (int)modelObj.Z)
            {
                double distance = DistanceToCenter(WorldPosition);
                if (distance <= (Radius * RadiusToPenResizeCircle))
                {
                    return LocationAction.SCALETRANSLATE;
                }
            }

            return LocationAction.NONE;
        }


        public override List<IAction> GetPenActionsForShapeAnnotation(Path path, IReadOnlyList<InteractionLogEvent> interaction_log, int VisibleSectionNumber)
        {
            List<IAction> listActions = [];
            if (path.HasSelfIntersection)
            {
                if (Z == VisibleSectionNumber)
                {
                    Polygon closedpath = new(path.SimplifiedFirstLoop);
                    if (VolumeCircle.Intersects(closedpath) || closedpath.Contains(VolumeCircle))
                    {
                        ChangeToPolygonAction action = new(modelObj, closedpath);
                        listActions.Add(action);
                    }

                    if (VolumeCircle.Covers(closedpath))
                    {
                        CutHoleAction cutHoleAction = new(modelObj, closedpath);
                        listActions.Add(cutHoleAction);
                    }
                }
            }
            else
            {
                if (Z == VisibleSectionNumber)
                {
                    Polyline line = new(path.SimplifiedPath);
                    ChangeToPolylineAction action = new(modelObj, line);
                    listActions.Add(action);

                    /*SortedDictionary<double, PointIndex> intersectedSegments = this.VolumeShapeAsRendered.IntersectingSegmentIndices(path.ToLineSegments());

                    if (intersectedSegments.Count >= 2)
                    {

                    }*/
                }


            }

            //Check for links to create
            listActions.AddRange(interaction_log.IdentifyPossibleLinkActions(modelObj.ID));
            return listActions;
        }


        public override LocationAction GetMouseClickActionForPositionOnAnnotation(Geometry.Vector2 WorldPosition, int VisibleSectionNumber, System.Windows.Forms.Keys ModifierKeys, out long LocationID)
        {
            LocationID = ID;

            if (ModifierKeys.ShiftOrCtrlPressed())
            {
                return LocationAction.NONE;
            }

            double distance = DistanceToCenter(WorldPosition);

            if (OverlappedLinkView != null)
            {
                if (OverlappedLinkView.Contains(WorldPosition))
                {
                    return LocationAction.CREATELINKEDLOCATION;
                }
            }

            if (VisibleSectionNumber == (int)modelObj.Z)
            {
                if (distance > Radius)
                {
                    return LocationAction.NONE;
                }
                else if (distance >= (Radius * RadiusToResizeCircle))
                {
                    return LocationAction.SCALE;
                }
                else if (distance >= (Radius * RadiusToLinkCircle))
                {
                    return LocationAction.CREATELINK;
                }
                else
                {
                    return LocationAction.TRANSLATE;
                }
            }

            throw new ArgumentException("Wrong section for location");
        }

        public override Viking.Common.HelpEntry[] Help => [
                    Viking.Common.HelpEntry.For(Viking.Common.HelpInput.PenContact, "Start a freehand stroke"),
                    Viking.Common.HelpEntry.For(Viking.Common.HelpInput.PenContact, "Resize and move", where: "near the center"),
                    Viking.Common.HelpEntry.Text("A closed loop that overlaps this circle offers Convert id to polygon"),
                    Viking.Common.HelpEntry.For(Viking.Common.HelpInput.LeftDrag, "Resize", where: "on the edge"),
                    Viking.Common.HelpEntry.For(Viking.Common.HelpInput.LeftDrag, "Create a link", where: "between the edge and the center"),
                    Viking.Common.HelpEntry.For(Viking.Common.HelpInput.LeftDrag, "Move the annotation", where: "on the center"),
                ];


        #endregion

        #region Linked Locations


        public ICanvasView GetAnnotationAtPosition(Geometry.Vector2 position)
        {
            ICanvasView? annotation = null;

            if (Contains(position))
            {
                if (OverlappedLinkView != null)
                {
                    annotation = OverlappedLinkView.GetAnnotationAtPosition(position);
                    if (annotation != null)
                    {
                        return annotation;
                    }
                }

                return this;
            }

            return null;
        }

        #endregion

        /// <summary>
        /// Alpha multiplier applied to a circle while its auto-polygonize proposal ring is hovered.
        /// Half opacity reads as a clear link without changing hue.
        /// </summary>
        private const float ProposalHoverAlphaScale = 0.5f;

        /// <summary>
        /// Width of the rim drawn around a circle whose fill has faded because it is large on screen, in screen pixels.
        /// Chosen by eye: visible over tissue without hiding it.
        /// </summary>
        private const double FadedRimScreenPixels = 3.0;

        /// <summary>Opacity of that rim, chosen by eye so the cell's edge reads as clearly as a polygon outline.</summary>
        private const float FadedRimAlpha = 0.9f;

        private RoundCurve.RoundCurve? _fadedRim;

        /// <summary>
        /// The rim of this circle, from the same polygon the overlap clip cuts other cells' outlines with
        /// (<see cref="WebAnnotation.UI.AutoPolygonize.AutoPolygonizeSelection.CircleToPolygon"/>), so the edge drawn is
        /// the edge an edit stops at. The ring's closing point is dropped: the curve closes itself.
        /// </summary>
        private RoundCurve.RoundCurve FadedRim => _fadedRim ??= CreateFadedRim();

        private RoundCurve.RoundCurve CreateFadedRim()
        {
            Geometry.Vector2[] ring = WebAnnotation.UI.AutoPolygonize.AutoPolygonizeSelection.CircleToPolygon(_VolumeCircle.Center, _VolumeCircle.Radius).ExteriorRing;
            return new RoundCurve.RoundCurve([.. ring.Take(ring.Length - 1)], true);
        }

        public static void Draw(GraphicsDevice device,
                          VikingXNA.Scene scene,
                          RoundCurve.CurveManager curveManager,
                          BasicEffect basicEffect,
                          OverlayShaderEffect overlayEffect,
                          LocationCircleView[] listToDraw)
        {
            var overlay = AnnotationOverlay.CurrentOverlay;
            float[] originalAlpha = new float[listToDraw.Length];
            CircleView[] backgroundCircles = new CircleView[listToDraw.Length];
            List<OverlappedLinkCircleView> overlappedLocations = [];
            List<LocationCircleView> fadedCircles = [];

            for (int i = 0; i < listToDraw.Length; i++)
            {
                LocationCircleView view = listToDraw[i];
                originalAlpha[i] = view.Alpha;
                float fade = view.GetAlphaFadeScalarForScene(scene);
                if (fade < 1f)
                    fadedCircles.Add(view);
                float alpha = originalAlpha[i] * fade;
                if (overlay?.IsAutoPolygonizeHoverSource(view.ID) == true)
                    alpha *= ProposalHoverAlphaScale;
                if (alpha != originalAlpha[i])
                    view.Alpha = alpha;

                backgroundCircles[i] = view.circleView;
                if (view.OverlappedLinkView is OverlappedLinkCircleView overlapped && overlapped.IsVisible(scene))
                    overlappedLocations.Add(overlapped);
            }

            if (overlappedLocations.Count > 0)
                OverlappedLinkCircleView.Draw(device, scene, basicEffect, overlayEffect, [.. overlappedLocations]);

            overlayEffect.InputLumaAlphaValue = 0.5f;
            CircleView.Draw(device, scene, OverlayStyle.Luma, backgroundCircles);

            for (int i = 0; i < listToDraw.Length; i++)
            {
                if (listToDraw[i].Alpha != originalAlpha[i])
                    listToDraw[i].Alpha = originalAlpha[i];
            }

            // A circle about the size of the screen fades its fill so the tissue shows through. Its rim stays drawn, so
            // the user sees where the other cell is: an outline drawn into it is clipped at this rim.
            float rimHalfWidth = (float)(FadedRimScreenPixels * scene.Camera.Downsample / 2.0);
            foreach (LocationCircleView view in fadedCircles)
                curveManager.Draw(view.FadedRim, rimHalfWidth, view.Color.SetAlpha(FadedRimAlpha), scene.ViewProj, 0, "Standard");
        }

        /// <summary>
        /// Draw the text for the location at the specified screen coordinates
        /// </summary>
        /// <param name="spriteBatch"></param>
        /// <param name="font"></param>
        /// <param name="ScreenDrawPosition">Center of the annotation in screen space, which is the coordinate system used for text</param>
        /// <param name="MagnificationFactor"></param>
        /// <param name="DirectionToVisiblePlane">The Z distance of the location to the plane viewed by user.</param>
        public override void DrawLabel(Microsoft.Xna.Framework.Graphics.SpriteBatch spriteBatch,
                              Microsoft.Xna.Framework.Graphics.SpriteFont font,
                              VikingXNA.Scene scene)
        {
            structureLabels.DrawLabel(spriteBatch, font, scene);

            OverlappedLinkView?.DrawLabel(spriteBatch, font, scene);

            return;
        }

        /// <summary>
        /// Returns an alpha value that fades if the circle fills the screen.
        /// </summary>
        /// <param name="scene"></param>
        /// <param name=""></param>
        /// <returns></returns>
        private float GetAlphaFadeScalarForScene(VikingXNA.Scene scene)
        {
            double ScreenFraction = (Radius * 2.0) / scene.MinVisibleWorldBorderLength;
            double MinScreenFraction = 0.25;
            double MaxScreenFraction = 1.5;
            if (ScreenFraction < MinScreenFraction)
            {
                return 1.0f;
            }
            else if (ScreenFraction > MaxScreenFraction)
            {
                return 0.25f;
            }
            else
            {
                Range screenFractionRange = new(MinScreenFraction, MaxScreenFraction);
                double scalar = screenFractionRange.Normalize(ScreenFraction, clip: true);
                //double scalar = (ScreenFraction - MaxScreenFraction) / (MinScreenFraction - MaxScreenFraction);
                scalar = 1f - scalar;
                if (scalar < 0.25f)
                    scalar = 0.25;

                return (float)scalar;
            }
        }

        private float GetAlphaForScale(float scale, float ViewingDistanceAlpha) => GetAlphaForScale(scale, ViewingDistanceAlpha, 1f, 0f, 0.05f, 2f, 0.6f);

        private static float GetAlphaForScale(float scale, float OptimalViewingAlpha, float MaxAlpha, float MinAlpha, float opaqueBelowScaleCutoff, float InvisibleAboveScaleCutoff, float OptimalViewingScale)
        {
            //adjust alpha depending on zoom factor
            float scaledAlpha = OptimalViewingAlpha;
            if (scale < opaqueBelowScaleCutoff)
            {
                scaledAlpha = 1;
            }
            else if (scale > InvisibleAboveScaleCutoff)
            {
                scaledAlpha = MinAlpha;
            }
            else
            {
                if (scale == OptimalViewingScale)
                {
                    scaledAlpha = OptimalViewingAlpha;
                }
                else if (scale < OptimalViewingScale)
                {
                    float AvailableRange = 1 - OptimalViewingScale;
                    scaledAlpha = ((AvailableRange) * ((scale - opaqueBelowScaleCutoff) / (OptimalViewingScale - opaqueBelowScaleCutoff))) + OptimalViewingScale;
                }

                else
                {
                    scaledAlpha = (scaledAlpha - ((scale - OptimalViewingScale) * (scaledAlpha / InvisibleAboveScaleCutoff)));
                }
            }

            return scaledAlpha;
        }

        /*

        private float BaseFontSizeForLocationType(LocationType typecode, int DirectionToVisiblePlane, float MagnificationFactor, Microsoft.Xna.Framework.Graphics.SpriteFont font)
        {
            switch (typecode)
            {
                case LocationType.POINT: // a point
                    if (DirectionToVisiblePlane == 0)
                        return MagnificationFactor * AnnotationOverlay.LocationTextScaleFactor;
                    else
                        return MagnificationFactor * AnnotationOverlay.ReferenceLocationTextScaleFactor;
                case LocationType.CIRCLE: // a circle
                    if (DirectionToVisiblePlane == 0)
                    {
                        return (((float)Radius / (float)font.LineSpacing) * MagnificationFactor) / 2;
                    }
                    else
                    {
                        float maxLines = (float)this.OffSectionRadius / (float)font.LineSpacing;

                        return (maxLines * MagnificationFactor) / 2;
                    }
                default:
                    return MagnificationFactor * AnnotationOverlay.LocationTextScaleFactor;
            }
        }

        

        
        */
        //#endregion

        internal override void OnParentPropertyChanged(object o, PropertyChangedEventArgs args)
        {
            if (IsParentPropertyAffectingLabels(args.PropertyName))
            {
                CreateLabelObjects();
            }

            base.OnParentPropertyChanged(o, args);
        }



        internal override void OnObjPropertyChanged(object o, PropertyChangedEventArgs args)
        {
            //ClearOverlappingLinkedLocationCache();

            //CreateViewObjects();
            if (IsLocationPropertyAffectingLabels(args.PropertyName))
            {
                CreateLabelObjects();
            }
        }


        /*
        protected override void OnLinkedObjectPropertyChanged(object o, PropertyChangedEventArgs args)
        {
            if(LocationObj.IsGeometryProperty(args.PropertyName))
            {
                this.ClearOverlappingLinkedLocationCache();
            }

            base.OnLinkedObjectPropertyChanged(o, args);
        }

        protected override void OnLinksChanged(object o, NotifyCollectionChangedEventArgs args)
        {
            DeregisterForLinkedLocationChangeEvents();
            ClearOverlappingLinkedLocationCache();
        }
        */
    }
}
