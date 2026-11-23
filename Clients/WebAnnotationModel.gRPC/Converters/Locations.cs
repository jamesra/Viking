using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using WebAnnotationModel.Objects;
using WebAnnotationModel.ServerInterface;
using Viking.AnnotationServiceTypes;
using Viking.AnnotationServiceTypes.gRPC.V1.Protos;
using Viking.AnnotationServiceTypes.Interfaces;
using System.ComponentModel;
using System.Data.Common;
using Geometry;
using Google.Protobuf.WellKnownTypes;
using Viking.AnnotationServiceTypes.gRPC.V1;
using CoordinateSpace = Viking.gRPC.Geometry.V1.CoordinateSpace;
using Microsoft.Extensions.DependencyInjection;
using WebAnnotationModel;

namespace WebAnnotationModel.gRPC.Converters
{ 

    public class LocationServerToClientConverter : IObjectConverter<Location, LocationObj>,
        IObjectConverter<ILocation, LocationObj>
    {
        public LocationObj Convert(Location src)
        {
            // DBAction is assigned last: every property setter marks the object UPDATE, and a location loaded from the
            // server must start NONE so it is neither sent back on Save nor skipped by later refreshes.
            var obj = new LocationObj(src.Id, src.ParentId)
            {
                Section = src.Section,
                MosaicShape = src.MosaicGeometry.ToShape2D(),
                VolumeShape = src.VolumeGeometry.ToShape2D(),
                TypeCode = LocationShapeConversion.TypeOf(src),
                Terminal = src.Terminal,
                OffEdge = src.OffEdge,
                Width = src.MosaicGeometry.WidthOf(),
                Username = src.Username,
                LastModified = src.LastModified?.ToDateTime() ?? default,
                DBAction = DBACTION.NONE,
            };

            ServerAttributes.Apply(obj.SetAttributes, src.Attributes, "location", src.Id);
            obj.SetLinksFromServerAsync(src.Links).ConfigureAwait(false).GetAwaiter().GetResult();
            return obj;
        }

        /// <summary>The stores' entry point; the gRPC client only ever receives proto <see cref="Location"/>s.</summary>
        /// <exception cref="ArgumentException"><paramref name="src"/> is not a proto <see cref="Location"/>.</exception>
        public LocationObj Convert(ILocation src)
        {
            if (src is Location concrete)
                return Convert(concrete);
            throw new ArgumentException(
                $"Expected {nameof(Location)}, got {src?.GetType().FullName ?? "null"}",
                nameof(src));
        }
    }

    public class LocationToLocationServerConverter : IObjectConverter<ILocation, Location>
    {
        public Location Convert(ILocation src)
        {
            if (src is Location loc)
                return loc;

            Location obj =
                new Location
                {
                    Attributes = src.Attributes,
                    Id = src.ID,
                    Section = src.SectionNumber,
                    MosaicGeometry = LocationShapeConversion.ParseShape(src.MosaicGeometryWKT).ToShape(src.TypeCode, CoordinateSpace.Mosaic, src.Width),
                    VolumeGeometry = LocationShapeConversion.ParseShape(src.VolumeGeometryWKT).ToShape(src.TypeCode, CoordinateSpace.Volume, src.Width),
                    VolumePosition = src.VolumePosition.XY().ToProtoVector2(),
                    MosaicPosition = src.MosaicPosition.XY().ToProtoVector2(),
                    Terminal = src.Terminal,
                    OffEdge = src.OffEdge,
                    Created = src.Created.ToTimestamp(),
                    Username = src.Username,
                    LastModified = src.LastModified.ToTimestamp(),

                };

            if (src.ParentID.HasValue)
                obj.ParentId = src.ParentID.Value;
              
            return obj;
        }
    }

    public class LocationClientToServerConverter : IObjectConverter<LocationObj, Location>,
        IObjectConverter<LocationObj, ILocation>
    {
        public Location Convert(LocationObj src)
        {
            // The type travels as the mosaic shape's case and fit; a line's width travels in the shape. Circles carry
            // their own radius in each space (the volume circle is the drawn one, the mosaic circle mapped from it).
            Location obj =
                new Location
                {
                    Id = src.ID,
                    MosaicGeometry = src.MosaicShape.ToShape(src.TypeCode, CoordinateSpace.Mosaic, src.Width),
                    VolumeGeometry = src.VolumeShape.ToShape(src.TypeCode, CoordinateSpace.Volume, src.Width),
                    Terminal = src.Terminal,
                    OffEdge = src.OffEdge,
                    Section = src.Section,
                    Username = src.Username ?? string.Empty,
                    Attributes = LocationAttributesXml(src),
                };

            if (src.ParentID.HasValue)
                obj.ParentId = src.ParentID.Value;

            ((IChangeAction)obj).DBAction = src.DBAction;

            return obj;
        }

        private static string LocationAttributesXml(LocationObj src)
        {
            try
            {
                return src.Attributes.ToXml() ?? string.Empty;
            }
            catch (NullReferenceException)
            {
                return string.Empty;
            }
        }

        ILocation IObjectConverter<LocationObj, ILocation>.Convert(LocationObj src) => Convert(src);
    }

    /// <summary>
    /// Copies a server refresh onto a cached location. Applied values are not local edits, so DBAction is left as it
    /// was: a location that mirrors the server stays <see cref="DBACTION.NONE"/> and the next Save does not send it back
    /// under the current user's name, and a queued UPDATE or DELETE stays queued. Fields the user edited and has not
    /// saved yet (<see cref="AnnotationModelObjBase{SERVER_INTERFACE}.IsLocallyEdited"/>) keep the user's value, as for
    /// structures (decision D-StructureRefreshPendingEdit). The shape fields (mosaic and volume shape, type, width)
    /// describe one geometry, so an edit to any of them keeps all four; a tag edit keeps every tag. Section, Username
    /// and links always take the server's value. LastModified takes it only when no field was kept, so a row that was
    /// merged in part is applied again by a later refresh instead of being skipped as unchanged.
    /// </summary>
    public class LocationServerToClientUpdater : IObjectUpdater<LocationObj, Location>,
        IObjectUpdater<LocationObj, ILocation>
    {
        /// <summary>The store's entry point; the gRPC client only ever receives proto <see cref="Location"/>s.</summary>
        /// <exception cref="ArgumentException"><paramref name="update"/> is not a proto <see cref="Location"/>.</exception>
        public Task<bool> Update(LocationObj obj, ILocation update)
        {
            if (update is Location loc)
                return Update(obj, loc);
            throw new ArgumentException(
                $"Expected {nameof(Location)}, got {update?.GetType().FullName ?? "null"}",
                nameof(update));
        }

        public async Task<bool> Update(LocationObj obj, Location update)
        {
            // The row is unchanged since the cached copy was made: skip parsing its shapes again. Links are a separate
            // table and can change without touching the row, so they are still synced.
            DateTime serverModified = update.LastModified?.ToDateTime() ?? default;
            if (serverModified != default && obj.LastModified == serverModified && obj.Section == update.Section)
            {
                await obj.SetLinksFromServerAsync(update.Links);
                return false;
            }

            bool updated = false;
            void OnPropertyChanged(object s, PropertyChangedEventArgs e) => updated = true;
            try
            {
                obj.PropertyChanged += OnPropertyChanged;

                bool keepAttributes = obj.IsLocallyEdited(nameof(LocationObj.Attributes));
                obj.ApplyServerValues(() =>
                {
                    bool keepShape = IsShapeLocallyEdited(obj);
                    bool keepTerminal = obj.IsLocallyEdited(nameof(LocationObj.Terminal));
                    bool keepOffEdge = obj.IsLocallyEdited(nameof(LocationObj.OffEdge));

                    obj.Section = update.Section;
                    if (!keepShape)
                    {
                        obj.MosaicShape = update.MosaicGeometry.ToShape2D();
                        obj.VolumeShape = update.VolumeGeometry.ToShape2D();
                        obj.TypeCode = LocationShapeConversion.TypeOf(update);
                        obj.Width = update.MosaicGeometry.WidthOf();
                    }
                    if (!keepTerminal)
                        obj.Terminal = update.Terminal;
                    if (!keepOffEdge)
                        obj.OffEdge = update.OffEdge;
                    obj.Username = update.Username;

                    // LastModified is what the unchanged-row check above compares. A row with a kept field was not
                    // taken whole: stamping it would make that check skip the row for good once the edit is abandoned
                    // (Escape, a failed save), leaving the kept field stale. A saved edit gets the server's new stamp.
                    if (!(keepShape || keepTerminal || keepOffEdge || keepAttributes))
                        obj.LastModified = update.LastModified.ToDateTime();
                });
                if (!keepAttributes)
                    await obj.SetAttributes(ServerAttributes.Parse(update.Attributes, "location", update.Id));
                await obj.SetLinksFromServerAsync(update.Links);
            }
            finally
            {
                obj.PropertyChanged -= OnPropertyChanged;
            }

            return updated;
        }

        /// <summary>
        /// True if the user changed any of the fields that make up the location's geometry. Taking the server's volume
        /// shape over the user's mosaic shape (or the reverse) would leave the volume cache describing another shape.
        /// </summary>
        private static bool IsShapeLocallyEdited(LocationObj obj) =>
            obj.IsLocallyEdited(nameof(LocationObj.MosaicShape))
            || obj.IsLocallyEdited(nameof(LocationObj.VolumeShape))
            || obj.IsLocallyEdited(nameof(LocationObj.TypeCode))
            || obj.IsLocallyEdited(nameof(LocationObj.Width));
    }

    /// <summary>
    /// Shape helpers for the gRPC location converters. Proto locations carry <c>viking.geometry.v1.Shape</c> (converted by
    /// <see cref="AnnotationShapes"/>); other <see cref="ILocation"/> sources carry WKT.
    /// </summary>
    internal static class LocationShapeConversion
    {
        /// <summary>The location's type, from its mosaic shape (its volume shape when it has none).</summary>
        public static LocationType TypeOf(Location src) =>
            (src.MosaicGeometry ?? src.VolumeGeometry)?.LocationTypeOf() ?? LocationType.POINT;

        /// <summary>
        /// Parses Viking WKT. A circle's CURVEPOLYGON (CIRCULARSTRING (...)) is read without the CIRCULARSTRING keyword,
        /// which the client parser does not know.
        /// </summary>
        public static IShape2D ParseShape(string wkt)
        {
            if (string.IsNullOrWhiteSpace(wkt))
                return null;

            // netstandard2.0 has no Replace(string, string, StringComparison).
            var normalized = wkt.Replace("CIRCULARSTRING", string.Empty);
            return normalized.ParseWKT();
        }

        /// <summary>The XY of a position.</summary>
        public static Vector2 XY(this Vector3 p) => new Vector2(p.X, p.Y);
    }

    public class LocationServerToMosaicShapeConverter : IBoundingBoxConverter<LocationObj>
    {
        public RTree.Rectangle BoundingRect(LocationObj obj)
        {
            return obj.MosaicShape.BoundingBox.ToRTreeRect(obj.Z);
        }
    }

    public class LocationServerToVolumeShapeConverter : IBoundingBoxConverter<LocationObj>
    {
        public RTree.Rectangle BoundingRect(LocationObj obj)
        {
            return obj.VolumeShape.BoundingBox.ToRTreeRect(obj.Z);
        }
    }
}
