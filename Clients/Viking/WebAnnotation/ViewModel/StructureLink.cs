using Geometry;
using Microsoft.SqlServer.Types;
using Microsoft.Xna.Framework.Graphics;
using SqlGeometryUtils;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Viking.Common;
using Viking.VolumeModel;
using VikingXNA;
using VikingXNAGraphics;
using WebAnnotation.View;
using WebAnnotationModel;

namespace WebAnnotation.ViewModel
{
    /// <summary>
    /// A StructureLink and the two locations that should be connected visually in a view
    /// </summary>
    public class SectionStructureLinkViewKey(StructureLinkKey link, long Source, long Target) : IEquatable<SectionStructureLinkViewKey>
    {
        public readonly StructureLinkKey LinkID = link;
        public readonly long SourceLocID = Source;
        public readonly long TargetLocID = Target;

        public static SectionStructureLinkViewKey CreateForNearestLocations(StructureLinkKey linkKey, ICollection<LocationCanvasView> SourceLocations, ICollection<LocationCanvasView> TargetLocations)
        {
            //Brute force a search for the shortest distance between the two structures.
            double MinDistance = double.MaxValue;
            LocationCanvasView? BestSourceLoc = null;
            LocationCanvasView? BestTargetLoc = null;

            if (SourceLocations.Count == 1 && TargetLocations.Count == 1)
            {
                return new SectionStructureLinkViewKey(linkKey, SourceLocations.First().ID, TargetLocations.First().ID);
            }

            foreach (LocationCanvasView SourceLoc in SourceLocations)
            {
                foreach (LocationCanvasView TargetLoc in TargetLocations)
                {
                    double dist = SourceLoc.Distance(TargetLoc.VolumeShapeAsRendered);
                    if (dist < MinDistance)
                    {
                        BestSourceLoc = SourceLoc;
                        BestTargetLoc = TargetLoc;
                        MinDistance = dist;
                    }
                }
            }

            if (BestSourceLoc != null)
            {
                return new SectionStructureLinkViewKey(linkKey, BestSourceLoc.ID, BestTargetLoc.ID);
            }

            return null;
        }

        public bool Equals(SectionStructureLinkViewKey other)
        {
            if ((other) is null)
            {
                return false;
            }

            if (!LinkID.Equals(other.LinkID))
            {
                return false;
            }

            return SourceLocID == other.SourceLocID && TargetLocID == other.TargetLocID;
        }
    }

    public delegate ContextMenuStrip StructureLinkContextMenuGeneratorDelegate(IViewStructureLink key);

    internal abstract class StructureLinkViewModelBase : Viking.Objects.UIObjBase, ICanvasGeometryView, IViewStructureLink, IContextMenu
    {
        private readonly StructureLinkObj modelObj;

        /// <summary>
        /// LocationOnSection is the location on the section being viewed
        /// </summary>
        public LocationObj SourceLocation;

        /// <summary>
        /// LocationOnSection is the location on the reference section
        /// </summary>
        public LocationObj TargetLocation;
        private readonly StructureLinkContextMenuGeneratorDelegate? ContextMenuGenerator = null;

        public override string ToString() => modelObj.ToString();

        public override int GetHashCode() => modelObj.GetHashCode();

        public override bool Equals(object obj)
        {
            if (obj is StructureLinkViewModelBase Obj)
            {
                return modelObj.Equals(Obj.modelObj);
            }

            StructureLinkObj? Obj2 = obj as StructureLinkObj;
            if (Obj2 != null)
            {
                return modelObj.Equals(Obj2);
            }

            return false;
        }

        public long SourceID => modelObj.SourceID;

        public long TargetID => modelObj.TargetID;

        public bool Bidirectional => modelObj.Bidirectional;

        /// <summary>The volume geometry of <see cref="SourceLocation"/>, which the link is drawn from.</summary>
        protected readonly LocationVolumeGeometry SourceGeometry;

        /// <summary>The volume geometry of <see cref="TargetLocation"/>, which the link is drawn to.</summary>
        protected readonly LocationVolumeGeometry TargetGeometry;

        /// <summary>
        /// A structure link drawn between two locations on one section, from their <see cref="LocationVolumeGeometry"/>
        /// (<see cref="AnnotationViewFactory.Create(SectionStructureLinkViewKey, IVolumeToSectionTransform)"/> makes them).
        /// </summary>
        public StructureLinkViewModelBase(SectionStructureLinkViewKey linkKey, LocationVolumeGeometry sourceGeometry, LocationVolumeGeometry targetGeometry)
            : base()
        {
            modelObj = Store.StructureLinks[linkKey.LinkID];
            SourceLocation = Store.Locations[linkKey.SourceLocID];
            TargetLocation = Store.Locations[linkKey.TargetLocID];
            SourceGeometry = sourceGeometry;
            TargetGeometry = targetGeometry;

            ContextMenuGenerator = StructureLink_CanvasContextMenuView.ContextMenuGenerator;
            CreateView(linkKey);
        }

        public override System.Windows.Forms.ContextMenuStrip ContextMenu
        {
            get
            {
                if (ContextMenuGenerator != null)
                {
                    return ContextMenuGenerator(this);
                }

                return null;

            }
        }

        public override void Delete()
        {
            Store.StructureLinks.Remove(modelObj);
            try
            {
                Store.StructureLinks.Save();
            }
            catch (System.ServiceModel.FaultException e)
            {
                AnnotationOverlay.ShowFaultExceptionMsgBox(e);
            }

        }

        public override void Save()
        {
            try
            {
                Store.StructureLinks.Save();
            }
            catch (System.ServiceModel.FaultException e)
            {
                AnnotationOverlay.ShowFaultExceptionMsgBox(e);
            }
        }


        /// <summary>
        /// Return true if two annotations can be joined with a structure link
        /// </summary>
        /// <param name="TargetObj"></param>
        /// <param name="OriginObj"></param>
        /// <returns></returns>
        public static bool IsValidStructureLinkTarget(LocationObj TargetObj, LocationObj OriginObj)
        {
            if (TargetObj is null || OriginObj is null)
            {
                return false;
            }

            //Cannot link a location object to itself
            if (TargetObj.ID == OriginObj.ID)
            {
                return false;
            }

            return IsValidStructureLinkTarget(TargetObj.Parent, OriginObj.Parent);
        }

        private static bool IsExistingLink(StructureObj TargetObj, StructureObj OriginObj)
        {
            //Do not recreate existing link
            if (TargetObj.LinksCopy.Any(link => (link.SourceID == TargetObj.ID && link.TargetID == OriginObj.ID) ||
                                                (link.SourceID == OriginObj.ID && link.TargetID == TargetObj.ID)))
            {
                return true;
            }

            //Do not recreate existing link
            if (OriginObj.LinksCopy.Any(link => (link.SourceID == TargetObj.ID && link.TargetID == OriginObj.ID) ||
                                                (link.SourceID == OriginObj.ID && link.TargetID == TargetObj.ID)))
            {
                return true;
            }

            return false;
        }

        /// <summary>True if two structures can be joined with a structure link (<see cref="StructureLinkRefusal"/> is null).</summary>
        public static bool IsValidStructureLinkTarget(StructureObj TargetObj, StructureObj OriginObj) =>
            StructureLinkRefusal(TargetObj, OriginObj) is null;

        /// <summary>
        /// Why <paramref name="TargetObj"/> and <paramref name="OriginObj"/> cannot be joined with a structure link, in words
        /// for the user, or null when they can. Refused: a structure and itself, a pair already linked, and a structure and
        /// one of its ancestors (both parent chains are walked; children of one parent may always link). The usual cause of
        /// the last is a child placed under the wrong parent.
        /// </summary>
        public static string? StructureLinkRefusal(StructureObj? TargetObj, StructureObj? OriginObj)
        {
            if (TargetObj is null || OriginObj is null)
                return "there is no structure to link to";

            return Refusal(TargetObj, OriginObj);

            string? Refusal(StructureObj? target, StructureObj? origin)
            {
                if (target is null || origin is null)
                    return "a parent structure is not loaded yet";

                bool top = ReferenceEquals(target, TargetObj) && ReferenceEquals(origin, OriginObj);
                if (target.ID == origin.ID)
                {
                    return top
                        ? "a structure cannot be linked to itself"
                        : $"#{target.ID} is a parent of the other structure, and a structure cannot be linked to its parents";
                }

                if (IsExistingLink(target, origin))
                {
                    return top
                        ? "these structures are already linked"
                        : $"#{target.ID} and #{origin.ID} are already linked, and one of them is a parent of a structure here";
                }

                // Children of one parent may always link.
                if (target.ParentID == origin.ParentID)
                    return null;

                // Cannot link to higher levels in either parent chain.
                if (origin.ParentID.HasValue && Refusal(target, origin.Parent) is string up)
                    return up;

                if (target.ParentID.HasValue && Refusal(target.Parent, origin) is string down)
                    return down;

                return null;
            }
        }

        /// <summary>
        /// Why the user cannot link <paramref name="target"/> to <paramref name="origin"/>, in words for the user, or null
        /// when a location link (same structure) or a structure link (different structures) is allowed.
        /// </summary>
        public static string? LinkRefusal(LocationObj? target, LocationObj? origin)
        {
            if (target is null || origin is null)
                return "there is no annotation to link to";
            if (target.ID == origin.ID)
                return "an annotation cannot be linked to itself";

            if (target.ParentID == origin.ParentID)
            {
                if (LocationLinkView.IsValidLocationLinkTarget(target, origin))
                    return null;
                if (target.Z == origin.Z)
                    return "both annotations belong to one structure on one section; link them across sections";
                return "these annotations are already linked";
            }

            return StructureLinkRefusal(target.Parent, origin.Parent);
        }

        public abstract bool IsVisible(Scene scene);
        public abstract bool Contains(Geometry.Vector2 Position);
        public abstract bool Intersects(LineSegment line);
        public abstract double Distance(Geometry.Vector2 Position);
        public abstract double DistanceFromCenterNormalized(Geometry.Vector2 Position);

        public abstract Geometry.Rectangle BoundingBox
        {
            get;
        }

        public StructureLinkKey Key => modelObj.ID;

        int ICanvasView.VisualHeight => 0;

        protected abstract void CreateView(SectionStructureLinkViewKey key);

        public abstract double Distance(SqlGeometry Position);
    }

    internal class StructureLinkCirclesView(SectionStructureLinkViewKey key, LocationVolumeGeometry source, LocationVolumeGeometry target) : StructureLinkViewModelBase(key, source, target), IColorView
    {
        public LineView lineView;
        public Geometry.LineSegment lineSegment;

        /// <summary>The sum of the two ends' volume radii.</summary>
        public double LineWidth => SourceGeometry.Radius + TargetGeometry.Radius;

        public double Radius => LineWidth / 2.0;

        public float alpha
        {
            get => color.A / 255.0f;
            set => lineView.Color = new Microsoft.Xna.Framework.Color(lineView.Color.R,
                                                                   lineView.Color.G,
                                                                   lineView.Color.B,
                                                                   (int)(value * 255.0f));
        }

        public Microsoft.Xna.Framework.Color color
        {
            get => lineView.Color;
            set => lineView.Color = value;
        }

        Microsoft.Xna.Framework.Color IColorView.Color { get => color; set => color = value; }

        /// <summary>Lets Del's fade-in scale the link's alpha.</summary>
        float IColorView.Alpha { get => alpha; set => alpha = value; }


        public static Microsoft.Xna.Framework.Color DefaultColor = new(255,
                255,
                255,
                128);

        public override double Distance(Geometry.Vector2 Position) => lineSegment.DistanceToPoint(Position) - Radius;

        public override double Distance(SqlGeometry shape) => lineSegment.ToSqlGeometry().STDistance(shape).Value;

        public override double DistanceFromCenterNormalized(Geometry.Vector2 Position) => lineSegment.DistanceToPoint(Position) / (LineWidth / 2.0);

        public override bool Contains(Geometry.Vector2 Position) => lineSegment.DistanceToPoint(Position) < LineWidth;

        public override bool Intersects(LineSegment line) => lineSegment.Intersects(line);

        public override bool IsVisible(Scene scene) =>
            //Do not draw unless the line is at least four pixels wide
            LineWidth >= Math.Max(scene.DevicePixelWidth, scene.DevicePixelHeight) * 4;

        public override Geometry.Rectangle BoundingBox => Geometry.Rectangle.Pad(lineSegment.BoundingBox, LineWidth);

        protected override void CreateView(SectionStructureLinkViewKey key)
        {
            StructureLinkObj link = Store.StructureLinks[key.LinkID];

            Geometry.Vector2 sourceVolumePosition = SourceGeometry.Center;
            Geometry.Vector2 targetVolumePosition = TargetGeometry.Center;

            lineView = new LineView(sourceVolumePosition, targetVolumePosition, Math.Min(SourceGeometry.Radius, TargetGeometry.Radius), DefaultColor,
                                    link.Bidirectional ? LineStyle.AnimatedBidirectional : LineStyle.AnimatedLinear);
            lineSegment = new LineSegment(sourceVolumePosition, targetVolumePosition);
        }

        public static void Draw(GraphicsDevice device,
                          VikingXNA.Scene scene,
                          RoundLineCode.RoundLineManager lineManager,
                          StructureLinkCirclesView[] listToDraw)
        {
            LineView[] linesToDraw = [.. listToDraw.Select(l => l.lineView)];

            LineView.Draw(device, scene, lineManager, linesToDraw);
        }

    }

    /// <summary>
    /// Link structures represented by curves
    /// </summary>
    internal class StructureLinkCurvesView : StructureLinkViewModelBase, IColorView
    {
        public LinkedPolyLineSimpleView lineView;
        public Geometry.LineSegment[] lineSegments;
        public static float DefaultLineWidth = 16.0f;

        /// <summary>The mean of the two ends' volume widths.</summary>
        public double LineWidth => (SourceGeometry.Width + TargetGeometry.Width) / 2.0;

        public double Radius => LineWidth / 2.0;

        public float alpha
        {
            get => color.A / 255.0f;
            set => lineView.Color = new Microsoft.Xna.Framework.Color(lineView.Color.R,
                                                                   lineView.Color.G,
                                                                   lineView.Color.B,
                                                                   (int)(value * 255.0f));
        }

        public Microsoft.Xna.Framework.Color color
        {
            get => lineView.Color;
            set => lineView.Color = value;
        }

        Microsoft.Xna.Framework.Color IColorView.Color { get => color; set => color = value; }

        /// <summary>Lets Del's fade-in scale the link's alpha.</summary>
        float IColorView.Alpha { get => alpha; set => alpha = value; }


        public static Microsoft.Xna.Framework.Color DefaultColor = new(255,
                255,
                255,
                192);

        public StructureLinkCurvesView(SectionStructureLinkViewKey key, LocationVolumeGeometry source, LocationVolumeGeometry target) : base(key, source, target)
        {
            CreateLineSegments();
        }

        private void CreateLineSegments() => lineSegments = [.. lineView.Lines.Select(l => new LineSegment(l.Source, l.Destination))];


        public override double Distance(Geometry.Vector2 Position) => lineSegments.Select(l => l.DistanceToPoint(Position) - Radius).Min();

        public override double Distance(SqlGeometry shape) => lineSegments.Select(l => l.ToSqlGeometry().STDistance(shape).Value).Min();

        public override double DistanceFromCenterNormalized(Geometry.Vector2 Position) => lineSegments.Select(l => l.DistanceToPoint(Position) / (LineWidth / 2.0)).Min();

        public override bool Contains(Geometry.Vector2 Position) => lineSegments.Any(l => l.DistanceToPoint(Position) < LineWidth);

        public override bool Intersects(LineSegment line) => lineSegments.Any(l => l.Intersects(line));

        public override bool IsVisible(Scene scene) =>
            //Do not draw unless the line is at least four pixels wide
            LineWidth >= Math.Max(scene.DevicePixelWidth, scene.DevicePixelHeight) * 4;

        public override Geometry.Rectangle BoundingBox
        {
            get
            {
                Geometry.Rectangle bbox = lineSegments[0].BoundingBox;
                foreach (LineSegment l in lineSegments)
                {
                    bbox = Geometry.Rectangle.Union(bbox, l.BoundingBox);
                }

                bbox = Geometry.Rectangle.Union(bbox, bbox.LowerLeft - new Geometry.Vector2(Radius, Radius));
                bbox = Geometry.Rectangle.Union(bbox, bbox.UpperRight + new Geometry.Vector2(Radius, Radius));

                return bbox;
            }
        }

        protected override void CreateView(SectionStructureLinkViewKey key)
        {
            StructureLinkObj link = Store.StructureLinks[key.LinkID];

            lineView = new LinkedPolyLineSimpleView([.. SourceGeometry.ControlPoints], [.. TargetGeometry.ControlPoints], (float)LineWidth, DefaultColor, link.Bidirectional ? LineStyle.AnimatedBidirectional : LineStyle.AnimatedLinear);
        }

        public static void Draw(GraphicsDevice device,
                          VikingXNA.Scene scene,
                          RoundLineCode.RoundLineManager lineManager,
                          StructureLinkCurvesView[] listToDraw)
        {
            LinkedPolyLineSimpleView[] linesToDraw = [.. listToDraw.Select(l => l.lineView)];

            LinkedPolyLineSimpleView.Draw(device, scene, lineManager, linesToDraw);
        }
    }
}
