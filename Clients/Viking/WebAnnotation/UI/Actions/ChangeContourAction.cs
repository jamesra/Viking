using Geometry;
using SqlGeometryUtils;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Viking.VolumeModel;
using VikingXNAGraphics;
using WebAnnotationModel;

namespace WebAnnotation.UI.Actions
{

    /// <summary>
    /// Replace the exterior contour of an annotation with the passed contour
    /// </summary>
    internal class Change2DContourAction : IAction, IEquatable<Change2DContourAction>
    {
        public readonly LocationObj Location;
        private readonly IVolumeToSectionTransform Transform;

        /// <summary>
        /// The mosaic space polygon we want to commit to the database
        /// </summary>
        public readonly Polygon NewMosaicPolygon;

        /// <summary>
        /// The volume space polygon we want to add to the location
        /// </summary>
        public readonly Polygon NewVolumePolygon;

        /// <summary>
        /// <see cref="NewVolumePolygon"/> as it will be drawn: its points are curve control points, so the choice shows the
        /// curve through them. Smoothed the first time it is drawn.
        /// </summary>
        public Polygon NewSmoothedVolumePolygon => _newSmoothedVolumePolygon.Value;

        private readonly Lazy<Polygon> _newSmoothedVolumePolygon;

        /// <summary>
        /// Cell ring the cut started from. When set, the choice fill reuses that triangulation
        /// instead of meshing <see cref="NewVolumePolygon"/> when the kept piece is almost the whole cell.
        /// </summary>
        internal Polygon PreviewOriginal;

        /// <summary>Cap removed from <see cref="PreviewOriginal"/> for a shrink choice. Not drawn by this action.</summary>
        internal Polygon PreviewExcludedPatch;

        /// <summary>Lobe added outside <see cref="PreviewOriginal"/> for a growth choice.</summary>
        internal Polygon PreviewAddedPatch;

        /// <summary>Pen path that cut <see cref="PreviewOriginal"/>. Used to keep the cap flood on the near side of the cut.</summary>
        internal IReadOnlyList<Vector2> PreviewPath;

        /// <summary>
        /// For a choice made by a stroke that splits a hole in two (<see cref="RetraceCommandAction.SHRINK_INTERNAL_RING"/>):
        /// the part of the hole, as drawn in volume space, that this choice fills. The choice previews only this part and a
        /// click on it picks the choice, so what the user clicks becomes part of the polygon. Null for every other choice, which
        /// previews and is clicked on its whole new shape. Set by <see cref="PolygonCut.AttachHoleFillParts"/>.
        /// </summary>
        internal Polygon? FilledHolePart;

        /// <summary>True for the hole-split choice that fills the smaller part of the hole. Its button says so.</summary>
        internal bool FillsSmallerHolePart;

        /// <summary>
        /// The location as drawn, set on the hole-split choice that fills the smaller part, so a click on the polygon outside
        /// the hole picks that choice. Null otherwise.
        /// </summary>
        internal Polygon? ClickOutsideHole;

        /// <summary>
        /// Where a click on the choice canvas picks this choice (<see cref="WebAnnotation.UI.Commands.ActionSelectionCanvasControl"/>):
        /// the part of the hole it fills plus, for the smaller part, the polygon itself; otherwise the whole new shape.
        /// The regions of the two hole-split choices do not overlap, so which one a click picks does not depend on their order.
        /// </summary>
        internal IReadOnlyList<IShape2D> ClickRegions =>
            FilledHolePart is null ? [NewSmoothedVolumePolygon]
            : ClickOutsideHole is null ? [FilledHolePart]
            : [FilledHolePart, ClickOutsideHole];

        public LocationAction Type => LocationAction.CHANGEBOUNDARY;

        public RetraceCommandAction RetraceType { get; } = RetraceCommandAction.NONE;

        public Action Execute => OnExecute;

        public static implicit operator Action(Change2DContourAction a)
        {
            return a.Execute;
        }

        /// <summary>
        /// Indicates if this action represents the ClockWiseContour when we are cutting a shape in half
        /// </summary>
        internal bool ClockwiseContour = false;

        public BuiltinTexture Icon { get; set; } = BuiltinTexture.None;
        public Change2DContourAction(long locationID, RetraceCommandAction retraceType, Polygon newMosaicPolygon, Polygon? newVolumePolygon = null, bool ClockwiseContour = false, IVolumeToSectionTransform? transform = null)
        {
            this.ClockwiseContour = ClockwiseContour;
            RetraceType = retraceType;
            Location = Store.Locations[locationID];

            Transform = transform ?? WebAnnotation.AnnotationOverlay.CurrentOverlay.Parent.Section.ActiveSectionToVolumeTransform;

            NewMosaicPolygon = newMosaicPolygon;
            NewVolumePolygon = newVolumePolygon ?? LocationVolumeGeometry.TryMapPolygon(newMosaicPolygon, Transform);
            _newSmoothedVolumePolygon = SmoothWhenDrawn(NewVolumePolygon);
        }

        public Change2DContourAction(LocationObj location, RetraceCommandAction retraceType, Polygon newMosaicPolygon, Polygon? newVolumePolygon = null, bool ClockwiseContour = false, IVolumeToSectionTransform? transform = null)
        {
            this.ClockwiseContour = ClockwiseContour;
            RetraceType = retraceType;
            Location = location;
            Transform = transform ?? AnnotationOverlay.CurrentOverlay.Parent.Section.ActiveSectionToVolumeTransform;

            NewMosaicPolygon = newMosaicPolygon;

            NewVolumePolygon = newVolumePolygon ?? LocationVolumeGeometry.TryMapPolygon(newMosaicPolygon, Transform);
            _newSmoothedVolumePolygon = SmoothWhenDrawn(NewVolumePolygon);
        }

        private static Lazy<Polygon> SmoothWhenDrawn(Polygon volumePolygon) =>
            new(() => volumePolygon?.Smooth(Global.NumClosedCurveInterpolationPointsForDisplay));

        public void OnExecute()
        {
            Microsoft.SqlServer.Types.SqlGeometry original_mosaic_polygon = Location.MosaicShape;
            //var mosaic_polygon = Transform.TryMapShapeVolumeToSection(NewVolumePolygon);
            WebAnnotation.View.PolygonViewTimingLog.MarkBoundaryChange(Location.ID, "ChangeContour");
            try
            {
                Location.SetShapeFromGeometryInSection(Transform, NewMosaicPolygon.ToSqlGeometry());
            }
            catch (ArgumentException e)
            {
                Trace.WriteLine($"Change2DContourAction: location {Location.ID} unchanged: {e.Message}", "WebAnnotation");
                return;
            }

            if (!WebAnnotation.UI.AutoPolygonize.OutlineOverlapClip.ClipBeforeSave(Location, Transform, original_mosaic_polygon, Location.TypeCode, AnnotationOverlay.CurrentOverlay?.Parent))
                return;

            if (AnnotationOverlay.SaveLocationsWithMessageBoxOnError())
                UndoManager.PushLocationShape("Change Contour", Location, Transform, original_mosaic_polygon, Location.TypeCode);
            else
                Location.SetShapeFromGeometryInSection(Transform, original_mosaic_polygon);
        }

        public bool Equals(IAction other)
        {
            if (ReferenceEquals(this, other))
            {
                return true;
            }

            if (Type != other.Type)
            {
                return false;
            }

            if (other is not Change2DContourAction other_action)
            {
                return false;
            }

            return Equals(other_action);
        }

        public bool Equals(Change2DContourAction other)
        {
            if (other.Location.ID != Location.ID)
            {
                return false;
            }

            return NewVolumePolygon.Equals(other.NewVolumePolygon);
        }

        public override string ToString() => $"{base.ToString()} {Type} {RetraceType}";
    }

    /// <summary>
    /// Replace the exterior contour of an annotation with the passed contour
    /// </summary>
    internal class Change1DContourAction(LocationObj location, Polyline newVolumePolyline, IVolumeToSectionTransform? transform = null) : IAction, IEquatable<Change1DContourAction>
    {
        public readonly LocationObj Location = location;
        private readonly IVolumeToSectionTransform Transform = transform ?? AnnotationOverlay.CurrentOverlay.Parent.Section.ActiveSectionToVolumeTransform;

        /// <summary>
        /// The volume space polygon we want to add to the location
        /// </summary>
        public readonly Polyline NewVolumePolyline = newVolumePolyline;

        /// <summary>
        /// The volume space polygon after smoothing
        /// </summary>
        public readonly Polyline NewSmoothVolumePolyline = newVolumePolyline.Smooth(Global.NumOpenCurveInterpolationPoints);

        public LocationAction Type => LocationAction.CHANGEBOUNDARY;

        public Action Execute => OnExecute;

        public static implicit operator Action(Change1DContourAction a)
        {
            return a.Execute;
        }

        /// <summary>
        /// Maps the new volume polyline to the section, replaces the location's shape with it, and saves it.
        /// Changes nothing, and writes a trace line, when any vertex of the polyline cannot be mapped to the section.
        /// On a save fault the location's original shape is restored.
        /// </summary>
        public void OnExecute()
        {
            Microsoft.SqlServer.Types.SqlGeometry originalShape = Location.MosaicShape;
            Polyline mosaic_shape = LocationVolumeGeometry.TryMapPolylineToMosaic(NewVolumePolyline, Transform);
            if (mosaic_shape is null)
            {
                Trace.WriteLine("Change1DContourAction: new polyline crosses an unmapped region of the section; location " + Location.ID + " unchanged.", "WebAnnotation");
                WebAnnotation.LocationActions.ShowUnmappedEdit(AnnotationOverlay.CurrentOverlay?.Parent,
                    "Part of the new line lies where this section has no registration mapping.", "Could not replace line");
                return;
            }

            try
            {
                Location.SetShapeFromGeometryInSection(Transform, mosaic_shape.ToSqlGeometry());
            }
            catch (ArgumentException e)
            {
                Trace.WriteLine($"Change1DContourAction: location {Location.ID} unchanged: {e.Message}", "WebAnnotation");
                WebAnnotation.LocationActions.ShowUnmappedEdit(AnnotationOverlay.CurrentOverlay?.Parent, e.Message, "Could not replace line");
                return;
            }

            if (AnnotationOverlay.SaveLocationsWithMessageBoxOnError())
                UndoManager.PushLocationShape("Change Contour", Location, Transform, originalShape, Location.TypeCode);
            else
                Location.SetShapeFromGeometryInSection(Transform, originalShape);
        }

        public bool Equals(IAction other)
        {
            if (ReferenceEquals(this, other))
            {
                return true;
            }

            if (Type != other.Type)
            {
                return false;
            }

            if (other is not Change1DContourAction other_action)
            {
                return false;
            }

            return Equals(other_action);
        }

        public bool Equals(Change1DContourAction other)
        {
            if (other.Location.ID != Location.ID)
            {
                return false;
            }

            return NewVolumePolyline.Equals(other.NewVolumePolyline);
        }

        public override string ToString() => $"{base.ToString()} {Type}";

    }
}
