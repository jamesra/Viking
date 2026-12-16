using Geometry;
using Microsoft.Xna.Framework;
using SqlGeometryUtils;
using System;
using System.Diagnostics;
using System.Linq;
using Viking.AnnotationServiceTypes.Interfaces;
using WebAnnotation.UI.AutoPolygonize;
using Viking.VolumeModel;
using VikingXNAGraphics;
using WebAnnotationModel;
using Vector2 = Microsoft.Xna.Framework.Vector2;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace WebAnnotation.UI.Actions
{
    /// <summary>
    /// Replace the exterior contour of an annotation with the passed contour
    /// </summary>
    internal class ChangeToPolygonAction : IAction, IActionView, IEquatable<ChangeToPolygonAction>
    {
        public readonly LocationObj Location;
        private readonly IVolumeToSectionTransform Transform;

        /// <summary>
        /// The volume space polygon we want to add to the location
        /// </summary>
        public readonly Polygon NewVolumePolygon;

        /// <summary>
        /// The volume space polygon after smoothing
        /// </summary>
        public readonly Polygon NewSmoothVolumePolygon;

        public LocationAction Type => LocationAction.CHANGETYPE;

        public Action Execute => OnExecute;

        public static implicit operator Action(ChangeToPolygonAction a)
        {
            return a.Execute;
        }

        public IRenderable? Passive { get; set; } = null;

        public IRenderable? Active { get; set; } = null;

        public BuiltinTexture Icon { get; set; } = BuiltinTexture.None;

        public ChangeToPolygonAction(LocationObj location, Polygon newVolumePolygon, IVolumeToSectionTransform? transform = null)
        {
            Location = location;
            Transform = transform ?? AnnotationOverlay.CurrentOverlay.Parent.Section.ActiveSectionToVolumeTransform;
            NewVolumePolygon = newVolumePolygon;
            NewSmoothVolumePolygon = NewVolumePolygon.Smooth(Global.NumClosedCurveInterpolationPoints, Global.PenSimplifyThreshold);

            CreateDefaultVisuals();
        }

        /// <summary>
        /// Maps the new volume polygon to the section, makes the location a curve polygon with that shape, and saves it.
        /// Changes nothing, and writes a trace line, when any vertex of the polygon cannot be mapped to the section.
        /// On a save fault the location's original type and shape are restored.
        /// </summary>
        public void OnExecute()
        {
            Microsoft.SqlServer.Types.SqlGeometry original_mosaic_polygon = Location.MosaicShape;
            LocationType originalType = Location.TypeCode;
            Polygon mosaic_polygon = LocationVolumeGeometry.TryMapPolygonToMosaic(NewVolumePolygon, Transform);
            if (mosaic_polygon is null)
            {
                Trace.WriteLine("ChangeToPolygonAction: new polygon crosses an unmapped region of the section; location " + Location.ID + " unchanged.", "WebAnnotation");
                WebAnnotation.LocationActions.ShowUnmappedEdit(AnnotationOverlay.CurrentOverlay?.Parent,
                    "Part of the new outline lies where this section has no registration mapping.", "Could not convert to polygon");
                return;
            }

            // An outline has no width (LocationTypeExtensions.HasWidth): a curve's width must go, or the server faults the
            // save. Every restore below and Ctrl+Z put it back.
            double? originalWidth = Location.StoredWidth;
            Location.TypeCode = LocationType.CURVEPOLYGON;
            Location.Width = null;
            try
            {
                Location.SetShapeFromGeometryInSection(Transform, mosaic_polygon.ToSqlGeometry());
            }
            catch (ArgumentException)
            {
                Location.TypeCode = originalType;
                Location.Width = originalWidth;
                throw;
            }

            if (!OutlineOverlapClip.ClipBeforeSave(Location, Transform, original_mosaic_polygon, originalType, AnnotationOverlay.CurrentOverlay?.Parent))
            {
                Location.Width = originalWidth;
                return;
            }

            if (!AnnotationOverlay.SaveLocationsWithMessageBoxOnError())
            {
                Location.TypeCode = originalType;
                Location.Width = originalWidth;
                Location.SetShapeFromGeometryInSection(Transform, original_mosaic_polygon);
                return;
            }

            UndoManager.PushLocationShape("Change Type", Location, Transform, original_mosaic_polygon, originalType, originalWidth);

            if (originalType == LocationType.CIRCLE)
                MergeWithSameStructure();
        }

        /// <summary>
        /// A loop drawn around a circle also takes in the structure's other circles it touches. Its polygons it touches are merged only
        /// after the user says so.
        /// </summary>
        private void MergeWithSameStructure()
        {
            Viking.UI.Controls.SectionViewerControl? parent = AnnotationOverlay.CurrentOverlay?.Parent;
            if (parent is null)
                return;

            SameStructureMerge.MergeAfterPenLoop(Location, parent, polygons =>
                System.Windows.Forms.MessageBox.Show(
                    parent,
                    polygons.Count == 1
                        ? $"The new outline overlaps another polygon of this structure (location {polygons[0].ID}). Merge them into one?"
                        : $"The new outline overlaps {polygons.Count} other polygons of this structure ({string.Join(", ", polygons.Select(p => p.ID))}). Merge them into one?",
                    "Merge polygons",
                    System.Windows.Forms.MessageBoxButtons.YesNo,
                    System.Windows.Forms.MessageBoxIcon.Question) == System.Windows.Forms.DialogResult.Yes);
        }

        public void CreateDefaultVisuals()
        {
            SolidPolygonView view = new(NewSmoothVolumePolygon, Color.Green.SetAlpha(0.5f));
            Passive = view;
            Active = new SolidPolygonView(NewSmoothVolumePolygon, Color.Green.SetAlpha(1f));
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

            if (other is not ChangeToPolygonAction other_action)
            {
                return false;
            }

            return Equals(other_action);
        }

        public bool Equals(ChangeToPolygonAction other)
        {
            if (other.Location.ID != Location.ID)
            {
                return false;
            }

            return NewVolumePolygon.Equals(other.NewVolumePolygon);
        }
    }

    /// <summary>
    /// Replace the exterior contour of an annotation with the passed contour
    /// </summary>
    internal class ChangeToPolylineAction : IAction, IActionView, IEquatable<ChangeToPolylineAction>
    {
        public readonly LocationObj Location;
        private readonly IVolumeToSectionTransform Transform;

        /// <summary>
        /// The volume space polygon we want to add to the location
        /// </summary>
        public readonly Polyline NewVolumePolyline;

        /// <summary>
        /// The volume space polygon after smoothing
        /// </summary>
        public readonly Polyline NewSmoothVolumePolyline;

        public LocationAction Type => LocationAction.CHANGETYPE;

        public Action Execute => OnExecute;

        public static implicit operator Action(ChangeToPolylineAction a)
        {
            return a.Execute;
        }

        public IRenderable? Passive { get; set; } = null;

        public IRenderable? Active { get; set; } = null;

        public BuiltinTexture Icon { get; set; } = BuiltinTexture.None;

        public ChangeToPolylineAction(LocationObj location, Polyline newVolumePolyline, IVolumeToSectionTransform? transform = null)
        {
            Location = location;
            Transform = transform ?? AnnotationOverlay.CurrentOverlay.Parent.Section.ActiveSectionToVolumeTransform;
            NewVolumePolyline = newVolumePolyline;
            NewSmoothVolumePolyline = NewVolumePolyline.Smooth(Global.NumClosedCurveInterpolationPoints);

            CreateDefaultVisuals();
        }

        /// <summary>
        /// Maps the new volume polyline to the section, makes the location a polyline with that shape, and saves it.
        /// Changes nothing, and writes a trace line, when any vertex of the polyline cannot be mapped to the section.
        /// On a save fault the location's original type and shape are restored.
        /// </summary>
        /// <exception cref="ArgumentException">The new shape cannot be set (see <c>SetShapeFromGeometryInSection</c>); the
        /// location keeps its original type, shape and width.</exception>
        public void OnExecute()
        {
            Microsoft.SqlServer.Types.SqlGeometry originalShape = Location.MosaicShape;
            LocationType originalType = Location.TypeCode;
            Polyline mosaic_polygon = LocationVolumeGeometry.TryMapPolylineToMosaic(NewVolumePolyline, Transform);
            if (mosaic_polygon is null)
            {
                Trace.WriteLine("ChangeToPolylineAction: new polyline crosses an unmapped region of the section; location " + Location.ID + " unchanged.", "WebAnnotation");
                WebAnnotation.LocationActions.ShowUnmappedEdit(AnnotationOverlay.CurrentOverlay?.Parent,
                    "Part of the new line lies where this section has no registration mapping.", "Could not convert to line");
                return;
            }

            // StoredWidth, not Width: Width never reads null (it reads at least the minimum width), so a polygon's missing
            // width would be restored as the minimum, which the database refuses on a polygon.
            double? originalWidth = Location.StoredWidth;
            Location.TypeCode = LocationType.POLYLINE;
            // A polygon has no width, and the database refuses a polyline without one: the new line gets the default line
            // width, as a freshly drawn line does (James, 2026-12-14, review q001496).
            Location.Width = originalWidth ?? Global.DefaultClosedLineWidth;
            try
            {
                Location.SetShapeFromGeometryInSection(Transform, mosaic_polygon.ToSqlGeometry());
            }
            catch (ArgumentException)
            {
                Location.TypeCode = originalType;
                Location.Width = originalWidth;
                throw;
            }

            if (LocationActions.SaveLineEdit())
            {
                UndoManager.PushLocationShape("Change Type", Location, Transform, originalShape, originalType, originalWidth);
            }
            else
            {
                Location.TypeCode = originalType;
                Location.Width = originalWidth;
                Location.SetShapeFromGeometryInSection(Transform, originalShape);
            }
        }

        public void CreateDefaultVisuals()
        {
            PolyLineView view = new(NewSmoothVolumePolyline, Color.Green.SetAlpha(0.5f));
            Passive = view;
            Active = new PolyLineView(NewSmoothVolumePolyline, Color.Green.SetAlpha(1f));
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

            if (other is not ChangeToPolylineAction other_action)
            {
                return false;
            }

            return Equals(other_action);
        }

        public bool Equals(ChangeToPolylineAction other)
        {
            if (other.Location.ID != Location.ID)
            {
                return false;
            }

            return NewVolumePolyline.Equals(other.NewVolumePolyline);
        }
    }
}
