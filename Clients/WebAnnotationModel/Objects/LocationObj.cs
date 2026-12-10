using Viking.AnnotationServiceTypes.Interfaces;
using AnnotationService.Types;
using Geometry;
using Microsoft.SqlServer.Types;
using SqlGeometryUtils;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using WebAnnotationModel.Objects;

namespace WebAnnotationModel
{

    public static class LocationTypeExtensions
    {
        public static bool AllowsClosed2DShape(this LocationType value)
        {
            return value switch
            {
                LocationType.POLYGON or LocationType.CURVEPOLYGON or LocationType.CLOSEDCURVE => true,
                _ => false,
            };
        }

        public static bool AllowsInteriorHoles(this LocationType value)
        {
            return value switch
            {
                LocationType.POLYGON or LocationType.CURVEPOLYGON => true,
                _ => false,
            };
        }

        public static bool AllowsOpen2DShape(this LocationType value)
        {
            return value switch
            {
                LocationType.POLYLINE or LocationType.OPENCURVE => true,
                _ => false,
            };
        }

        /// <summary>
        /// True for the types that have a width (polyline, open and closed curve). The database's chk_Location_Width requires
        /// a width for these and refuses one on every other type, so a save that breaks the rule faults on the server.
        /// </summary>
        public static bool HasWidth(this LocationType value)
        {
            return value switch
            {
                LocationType.POLYLINE or LocationType.OPENCURVE or LocationType.CLOSEDCURVE => true,
                _ => false,
            };
        }
    }

    public class LocationObj : WCFObjBaseWithKey<long, Location>, ILocationReadOnly
    {
        /// <summary>
        /// True when <paramref name="propertyName"/> is a shape field that requires tearing down and rebuilding the
        /// canvas view. Store merges raise named events only; an empty name is not treated as geometry.
        /// </summary>
        public static bool IsGeometryProperty(string propertyName)
        {
            return propertyName switch
            {
                "MosaicShape" => true,
                // Radius is derived from the shape and always changes together with MosaicShape, which already
                // reported the geometry change. Counting it here made every shape edit rebuild each view twice.
                "Width" => true,
                _ => false,
            };
        }

        public override long ID => Data.ID;

        /// <summary>
        /// The ID for newo bjects can change from a negative number to the number in the database.
        /// In this case make sure we always return the same hash code.  As a result this is called for each object only once.
        /// </summary>
        /// <returns></returns>
        protected override int GenerateHashCode() => (int)(ID % int.MaxValue);

        public string Label
        {
            get
            {
                if (Parent is null)
                    return "";

                if (Parent.Type is null)
                    return "";

                return Parent.Type.Code + " " + Parent.ID.ToString();
            }
        }

        public long? ParentID => Data.ParentID;

        /// <summary>
        /// Parent structure IDs with a background server fetch running. Shared by every location, so many
        /// locations on one missing parent, each read several times while its views are built, ask the server once.
        /// </summary>
        private static readonly ConcurrentDictionary<long, byte> ParentFetchesInFlight = new();

        /// <summary>
        /// Runs <paramref name="fetch"/> for <paramref name="parentID"/> on the thread pool unless a fetch for the same ID is still running.
        /// The ID is released when the fetch returns or throws, so a read after a miss or a failure asks again.
        /// </summary>
        /// <param name="parentID">Structure ID to fetch.</param>
        /// <param name="fetch">Fetches the structure into the store. <see cref="Parent"/> passes the structure store's server lookup.</param>
        /// <returns>The started fetch, or null when a fetch for <paramref name="parentID"/> is already running.</returns>
        internal static Task RequestParentOnce(long parentID, Action<long> fetch)
        {
            if (!ParentFetchesInFlight.TryAdd(parentID, 0))
                return null;

            return Task.Run(() =>
            {
                try
                {
                    fetch(parentID);
                }
                finally
                {
                    ParentFetchesInFlight.TryRemove(parentID, out _);
                }
            });
        }

        /// <summary>
        /// The parent structure if it is in the local store, otherwise null.
        /// A null result with a <see cref="ParentID"/> starts a background fetch of the parent, at most one per ID at a time.
        /// </summary>
        public StructureObj Parent
        {
            get
            {
                //       if (_Parent != null)
                //                    return _Parent;

                if (ParentID.HasValue == false)
                    return null;

                return ParentLookup(ParentID.Value);
            }
        }

        /// <summary>
        /// How <see cref="Parent"/> finds a structure: the local store, queueing one background fetch when it is missing.
        /// Tests that build location views replace it, because the WCF stores cannot start without a service configuration.
        /// </summary>
        internal static Func<long, StructureObj> ParentLookup = DefaultParentLookup;

        /// <summary>The production <see cref="ParentLookup"/>.</summary>
        internal static StructureObj DefaultParentLookup(long parentID)
        {
            StructureObj parent = Store.Structures.GetObjectByID(parentID, false);

            //Queue a request for later
            if (parent is null)
            {
                RequestParentOnce(parentID, id => Store.Structures.GetObjectByID(id));
            }

            return parent;
        }


        private Vector2? _MosaicPosition;

        public Vector2 Position
        {
            get
            {

                if (!_MosaicPosition.HasValue)
                {
                    _MosaicPosition = CenterOfLocationShape(this.TypeCode, this.MosaicShape);
                    //_MosaicPosition = new Vector2(Data.Position.X, Data.Position.Y);
                }
                /*

                if (!_MosaicPosition.HasValue)
                    _MosaicPosition = this.MosaicShape.Centroid();

                return this.Data.MosaicShape.ToCentroid(); 
                */

                return _MosaicPosition.Value;


            }
            /*
            set
            {
                if (Vector2.Equals(this.Position, value))
                    return;

                OnPropertyChanging("Position");

                AnnotationPoint point = new AnnotationPoint();
                point.X = value.X;
                point.Y = value.Y;
                point.Z = Data.Position.Z;
                Data.Position = point;
                _MosaicPosition = value; 
                OnPropertyChanged("Position");

                SetDBActionForChange();
            }*/
        }


        private Vector2? _VolumePosition;
        /// <summary>
        /// VolumeX is the x position in volume space. It only exists to inform the database of an estimate of the locations position in volume space.
        /// We want the database to have this value so data processing tools don't need to implement the transforms
        /// It should not be used by the viewer since the viewer can calculate the value.*/
        /// </summary>
        public Vector2 VolumePosition
        {
            get
            {

                if (!_VolumePosition.HasValue)
                {
                    _VolumePosition = CenterOfLocationShape(this.TypeCode, this.VolumeShape);
                    //_VolumePosition = Data.VolumeShape.Centroid();
                    //_VolumePosition = new Vector2(Data.VolumePosition.X, Data.VolumePosition.Y);
                }
                /*
                if (!_VolumePosition.HasValue)
                    _VolumePosition = this.VolumeShape.Centroid();
                */
                return _VolumePosition.Value;
            }

            /*
            set
            {
                if (Vector2.Equals(this.VolumePosition, value))
                    return;

                OnPropertyChanging("VolumePosition");

                AnnotationPoint point = new AnnotationPoint();
                point.X = value.X;
                point.Y = value.Y;
                point.Z = Data.Position.Z;
                Data.VolumePosition = point;
                _VolumePosition = value;
                OnPropertyChanged("VolumePosition");

                //                SetDBActionForChange();
            }*/

        }

        private static Vector2 CenterOfLocationShape(LocationType type, Microsoft.SqlServer.Types.SqlGeometry shape)
        {
            return type switch
            {
                LocationType.POINT or LocationType.CIRCLE or LocationType.ELLIPSE => shape.BoundingBox().Center,
                _ => shape.Centroid(),
            };
        }

        /// <summary>
        /// This is readonly because changing it would break a datastructure in location store
        /// and also would require update of X,Y to the section space of the different section
        /// </summary>
        public double Z => Data.Position.Z;

        private Microsoft.SqlServer.Types.SqlGeometry _VolumeShape;
        public Microsoft.SqlServer.Types.SqlGeometry VolumeShape
        {
            get
            {
                if (_VolumeShape is null && Data.VolumeShapeWKB != null)
                {
                    //_VolumeShape = Data.VolumeShape.ToSqlGeometry();
                    _VolumeShape = Data.VolumeShapeWKB.ToSqlGeometry();
                }
                return _VolumeShape;
            }
            set
            {
                Debug.Assert(value != null);
                if (value is null)
                    return;

                //                DbGeometry newValue = value.ToDbGeometry();
                if (VolumeShape != null && VolumeShape.SpatialEquals(value)) return;

                OnPropertyChanging("VolumeShape");

                OnPropertyChanging("VolumePosition");
                _VolumePosition = value.Centroid();
                OnPropertyChanged("VolumePosition");

                //Data.VolumeShape = newValue;
                Data.VolumeShapeWKB = value.AsBinary();
                _VolumeShape = value;
                OnPropertyChanged("VolumeShape");

                SetDBActionForChange();
            }

        }

        private Microsoft.SqlServer.Types.SqlGeometry _MosaicShape;
        public Microsoft.SqlServer.Types.SqlGeometry MosaicShape
        {
            get
            {
                if (_MosaicShape is null && Data.MosaicShapeWKB != null)
                {
                    _MosaicShape = Data.MosaicShapeWKB.ToSqlGeometry();
                }
                return _MosaicShape;
            }
            set
            {
                Debug.Assert(value != null);
                if (value is null)
                    return;

                //DbGeometry newValue = value.ToDbGeometry();
                if (MosaicShape != null && MosaicShape.SpatialEquals(value)) return;

                OnPropertyChanging("MosaicShape");

                OnPropertyChanging("Position");
                _MosaicPosition = value.Centroid();
                OnPropertyChanged("Position");

                //Data.MosaicShape = newValue;
                Data.MosaicShapeWKB = value.AsBinary();
                _MosaicShape = null;
                // Update the radius before the shape change is announced: the views built in response read it.
                _Radius = CalculateRadius(value);
                OnPropertyChanged("MosaicShape");

                OnPropertyChanging("Radius");
                OnPropertyChanged("Radius");

                SetDBActionForChange();
            }
        }


        /// <summary>
        /// Record the hashcode of the volume transform used to map the location. 
        /// </summary>
        public long? VolumeTransformID = new int?();

        /// <summary>
        /// Return true if the location's volume position has not yet been mapped by this Viking client
        /// </summary>
        public bool VolumePositionHasBeenCalculated => this.VolumeTransformID.HasValue;

        public void ResetVolumePositionHasBeenCalculated() => this.VolumeTransformID = new int?();

        private double CalculateRadius(Microsoft.SqlServer.Types.SqlGeometry shape)
        {
            if (shape.STDimension() == 0)
            {
                return 8;
            }
            else if (shape.STDimension() == 1)
            {
                return shape.STLength().Value / 2.0;
            }
            else if (shape.STDimension() == 2)
            {
                return Math.Sqrt(shape.STArea().Value / Math.PI);
            }
            else
                return this.Width.Value / 2.0;
        }

        private double CalculateRadius(System.Data.Entity.Spatial.DbGeometry shape)
        {
            if (shape.Dimension == 1)
            {
                return shape.Length.Value / 2.0;
            }
            else if (shape.Dimension == 2)
                return Math.Sqrt(shape.Area.Value / Math.PI);
            else
                return this.Width.Value / 2.0;
        }

        private double? _Radius;
        public double Radius
        {
            get
            {
                if (!_Radius.HasValue)
                {
                    _Radius = CalculateRadius(MosaicShape);
                    Debug.Assert(_Radius > 0);
                }

                return _Radius.Value;
            }
            /*
            set {
                if (Data.Radius == value)
                    return;

                OnPropertyChanging("Radius");
                Data.Radius = value;
                OnPropertyChanged("Radius");

                if (this.TypeCode == LocationType.CIRCLE)
                {
                    this.MosaicShape = SqlGeometryUtils.GeometryExtensions.ToCircle(this.Position.X,
                                           this.Position.Y,
                                           this.Z,
                                           value);

                    this.VolumeShape = SqlGeometryUtils.GeometryExtensions.ToCircle(this.VolumePosition.X,
                                           this.VolumePosition.Y,
                                           this.Z,
                                           value);
                }
                 
                SetDBActionForChange();
            }
            */
        }

        private const double g_MinimumWidth = 1.0;
        /// <summary>
        /// The width as stored and sent to the server: null when the location has none. <see cref="Width"/> never returns null
        /// (it reads at least the minimum width), so save and restore code that must keep a missing width missing reads this.
        /// </summary>
        public double? StoredWidth => Data.Width;

        public double? Width
        {
            get
            {
                if (Data.Width.HasValue && Data.Width < g_MinimumWidth)
                {
                    return g_MinimumWidth;
                }
                else if (Data.Width.HasValue == false)
                {
                    return g_MinimumWidth;
                }

                return Data.Width;
            }
            set
            {
                if (Data.Width == value)
                    return;

                OnPropertyChanging("Width");
                Data.Width = value;
                OnPropertyChanged("Width");

                SetDBActionForChange();
            }
        }

        public LocationType TypeCode
        {
            get => (LocationType)Data.TypeCode;
            set
            {
                if (Data.TypeCode == (short)value)
                    return;

                OnPropertyChanging("TypeCode");
                Data.TypeCode = (short)value;
                SetDBActionForChange();
                OnPropertyChanged("TypeCode");
            }
        }

        /// <summary>
        /// This column is set to true when the location has one link and is not marked as terminal.  It means the
        /// Location is a dead-end and the user did not mark it as a dead end, which means it may actually continue
        /// and the user was distracted
        /// </summary>
        public bool IsUnverifiedTerminal
        {
            get
            {
                if (NumLinks >= 2)
                    return false;
                return !(Terminal || OffEdge || VericosityCap || Untraceable);
            }
        }

        /// <summary>
        /// This should return true when we know no further annotation will proceed from this point
        /// </summary>
        public bool IsVerifiedTerminal => (Terminal || OffEdge || VericosityCap || Untraceable);


        /// <summary>
        /// This is readonly because changing it would break a datastructure in location store
        /// and also would require update of X,Y to the section space of the different section
        /// </summary>
        public int Section => (int)Data.Section;

        /// <summary>
        /// Name of the last user to edit the location
        /// </summary>
        public string Username => Data.Username;

        private readonly object LinkLock = new();

        private ObservableCollection<long> _ObservableLinks = null;
        private ReadOnlyObservableCollection<long> _ReadOnlyObservableLinks = null;

        public long[] LinksCopy
        {
            get
            {
                lock (LinkLock)
                {
                    if (_ObservableLinks is null)
                        return [];

                    return [.. _ObservableLinks];
                }
            }
        }

        /// <summary>
        /// This needs sorting out.  Do we need this as an observable collection or should 
        /// we fire our own collection changed events with Add/Remove link calls.
        /// </summary>
        public ReadOnlyObservableCollection<long> Links
        {
            get
            {
                lock (LinkLock)
                {
                    if (_ObservableLinks is null)
                    {
                        _ObservableLinks = Data.Links != null ? new ObservableCollection<long>(Data.Links) : [];

                        _ReadOnlyObservableLinks = new ReadOnlyObservableCollection<long>(_ObservableLinks);
                    }

                    return _ReadOnlyObservableLinks;
                    /*
                    return new ReadOnlyObservableCollection<long>(_Links); 
                    if (_Links is null)
                    {
                        //Initialize from the Data object
                        if (Data.Links is null)
                        {
                            _Links = new ObservableCollection<long>();
                            _Links.CollectionChanged += this.OnLinksChanged;
                        }
                        else
                        {
                            _Links = new ObservableCollection<long>(Data.Links);
                            _Links.CollectionChanged += this.OnLinksChanged;
                        }
                    }

                    return _Links;
                    */
                }
            }
        }

        /// <summary>
        /// The number of locations linked to this annotation.
        /// </summary>
        public int NumLinks
        {
            get
            {
                if (_ObservableLinks is null)
                {
                    if (Data.Links is null)
                        return 0;
                    else
                        return Data.Links.Length;
                }
                else
                {
                    //Debug.Assert(Data.Links.Length == Links.Count);
                    return _ObservableLinks.Count;
                }
            }
        }

        /// <summary>
        /// Set when the store drops this location to free memory (its section is evicted), not because it was deleted.
        /// Its links still exist on the server, so the locations they join keep them (<see cref="LocationLinkStore"/>).
        /// </summary>
        internal volatile bool Evicted;

        /// <summary>
        /// Allows LocationLinkStore to adjust the client after a link is created
        /// </summary>
        /// <param name="ID"></param>
        internal void AddLink(long ID)
        {
            if (ID == this.ID)
                throw new ArgumentException("Can't add own ID from location links");

            lock (LinkLock)
            {
                if (Links.Contains(ID))
                    return;

                _ObservableLinks.Add(ID);

                this.Data.Links = [.. this._ObservableLinks];
            }
        }

        /// <summary>
        /// Adjust the client after a link is removed
        /// </summary>
        /// <param name="ID"></param>
        internal void RemoveLink(long ID)
        {
            if (ID == this.ID)
                throw new ArgumentException("Can't remove own ID from location links");

            lock (LinkLock)
            {
                if (!Links.Contains(ID))
                    return;

                _ObservableLinks.Remove(ID);

                this.Data.Links = _ObservableLinks.Count > 0 ? [.. this._ObservableLinks] : null;

            }
        }

        /// <summary>
        /// True if the location marks where a structure process ends as part of normal biology
        /// </summary>
        public bool Terminal
        {
            get => Data.Terminal;
            set
            {
                if (Data.Terminal == value)
                    return;

                OnPropertyChanging("Terminal");
                Data.Terminal = value;
                SetDBActionForChange();
                OnPropertyChanged("Terminal");
            }
        }

        /// <summary>
        /// True if the location marks where a structure goes off the edge of a volume
        /// </summary>
        public bool OffEdge
        {
            get => Data.OffEdge;
            set
            {
                if (Data.OffEdge == value)
                    return;

                OnPropertyChanging("OffEdge");
                Data.OffEdge = value;
                SetDBActionForChange();
                OnPropertyChanged("OffEdge");
            }
        }

        /// <summary>
        /// True if the location is a vericosity cap, this terminates a process in a structure
        /// </summary>
        public bool VericosityCap => Attributes.Any(a => a.Name == "Varicosity Cap");

        /// <summary>
        /// True if the location indicates a boundary beyond which the structure cannot be traced
        /// </summary>
        public bool Untraceable => Attributes.Any(a => a.Name == "Untraceable");

        public DateTime LastModified => new(Data.LastModified, DateTimeKind.Utc);

        List<ObjAttribute> _Attributes = null;

        public IEnumerable<ObjAttribute> Attributes
        {
            get
            {

                _Attributes ??= ObjAttribute.Parse(Data.AttributesXml, "location", Data.ID);

                return _Attributes;
            }
            set
            {
                if (Data.AttributesXml is null && value is null)
                    return;

                string xmlstring = ObjAttribute.ToXml(value);

                if (xmlstring == "")
                    xmlstring = null;

                if (Data.AttributesXml != xmlstring)
                {
                    OnPropertyChanging("Attributes");

                    Data.AttributesXml = xmlstring;
                    _Attributes = null;

                    //Refresh the tags
                    SetDBActionForChange();
                    OnPropertyChanged("Attributes");
                }
            }
        }

        ulong ILocationReadOnly.ID => (ulong)this.ID;

        ulong ILocationReadOnly.ParentID => (ulong)this.ParentID;

        bool ILocationReadOnly.Terminal => this.Terminal;

        bool ILocationReadOnly.OffEdge => this.OffEdge;

        bool ILocationReadOnly.IsVericosityCap => this.VericosityCap;

        bool ILocationReadOnly.IsUntraceable => this.Untraceable;

        IDictionary<string, string> ILocationReadOnly.Attributes => this.Attributes.ToDictionary(i => i.Name, i => i.Value);

        long ILocationReadOnly.UnscaledZ => (long)this.Data.Position.Z;

        string ILocationReadOnly.TagsXml => this.Data.AttributesXml;

        LocationType ILocationReadOnly.TypeCode => this.TypeCode;

        double ILocationReadOnly.Z => throw new NotImplementedException(); //Need to know scale of volume

        SqlGeometry ILocationReadOnly.Geometry => this.VolumeShape;

        /// <summary>
        /// Add the specified name to the attributes if it does not exists, removes it 
        /// </summary>
        /// <param name="tag"></param>
        public bool ToggleAttribute(string tag, string value = null)
        {
            ObjAttribute attrib = new(tag, value);
            List<ObjAttribute> listAttributes = [.. this.Attributes];
            bool InList = listAttributes.ToggleAttribute(tag, value);
            this.Attributes = listAttributes;
            return InList;
        }

        /// <summary>Moves the tag one step along <paramref name="values"/> (<see cref="AttributeExtensions.CycleAttribute"/>).</summary>
        /// <returns>The tag's value afterwards; null when the tag was removed.</returns>
        public string CycleAttribute(string tag, IReadOnlyList<string> values, string owner)
        {
            List<ObjAttribute> listAttributes = [.. this.Attributes];
            string value = listAttributes.CycleAttribute(tag, values, owner);
            this.Attributes = listAttributes;
            return value;
        }

        public LocationObj()
        {
            Data = new Location();
        }

        public LocationObj(Location obj)
        {
            Data = obj;
        }

        public LocationObj(StructureObj parent,
                           int SectionNumber, LocationType shapeType)
        {
            this.Data = new Location
            {
                DBAction = AnnotationService.Types.DBACTION.INSERT,
                ID = Store.Locations.GetTempKey(),
                TypeCode = (short)shapeType
            };

            if (shapeType == LocationType.CIRCLE)
                this.Data.Radius = 16;

            if (shapeType == LocationType.POINT)
                this.Data.Radius = 16;

            this.Data.Links = null;

            //this.Data.MosaicShape = mosaicShape.ToDbGeometry();
            //this.Data.VolumeShape = volumeShape.ToDbGeometry();

            this.Data.Section = SectionNumber;

            if (parent != null)
            {
                this.Data.ParentID = parent.ID;
            }
        }

        public LocationObj(StructureObj parent,
                            Microsoft.SqlServer.Types.SqlGeometry mosaicShape, Microsoft.SqlServer.Types.SqlGeometry volumeShape,
                           int SectionNumber, LocationType shapeType) : this(parent, SectionNumber, shapeType)
        {
            //this.Data.MosaicShape = mosaicShape.ToDbGeometry();
            //this.Data.VolumeShape = volumeShape.ToDbGeometry();

            this.Data.MosaicShapeWKB = mosaicShape.AsBinary();
            this.Data.VolumeShapeWKB = volumeShape.AsBinary();
        }


        /// <summary>
        /// Merges a server/store <see cref="Location"/> into this object and raises named change events only for fields
        /// that differ. Shape WKB changes raise a single <c>MosaicShape</c> notify (not Radius) so
        /// <see cref="IsGeometryProperty"/> rebuilds the view once. Called by the location store's <c>InternalUpdate</c>.
        /// </summary>
        internal override void Update(Location newdata)
        {
            Debug.Assert(Data.ID == newdata.ID);
            Data.DBAction = AnnotationService.Types.DBACTION.NONE;

            bool shapeChanged = !ByteArraysEqual(Data.MosaicShapeWKB, newdata.MosaicShapeWKB)
                || !ByteArraysEqual(Data.VolumeShapeWKB, newdata.VolumeShapeWKB);
            bool widthChanged = Data.Width != newdata.Width;
            bool terminalChanged = Data.Terminal != newdata.Terminal;
            bool offEdgeChanged = Data.OffEdge != newdata.OffEdge;
            bool typeChanged = Data.TypeCode != newdata.TypeCode;
            bool closedChanged = Data.Closed != newdata.Closed;
            bool parentChanged = Data.ParentID != newdata.ParentID;
            bool attributesChanged = !string.Equals(Data.AttributesXml, newdata.AttributesXml, StringComparison.Ordinal);

            if (shapeChanged)
                OnPropertyChanging("MosaicShape");
            if (widthChanged)
                OnPropertyChanging("Width");
            if (terminalChanged)
                OnPropertyChanging("Terminal");
            if (offEdgeChanged)
                OnPropertyChanging("OffEdge");
            if (typeChanged)
                OnPropertyChanging("TypeCode");
            if (closedChanged)
                OnPropertyChanging("Closed");
            if (parentChanged)
                OnPropertyChanging("ParentID");
            if (attributesChanged)
                OnPropertyChanging("Attributes");

            Data.Closed = newdata.Closed;
            Data.TypeCode = newdata.TypeCode;
            Data.Position = newdata.Position;
            Data.VolumePosition = newdata.VolumePosition;
            Data.Radius = newdata.Radius;
            Data.Section = newdata.Section;
            Data.Terminal = newdata.Terminal;
            Data.OffEdge = newdata.OffEdge;
            Data.ParentID = newdata.ParentID;
            Data.Username = newdata.Username;
            Data.LastModified = newdata.LastModified;
            Data.Links = newdata.Links;
            Data.Width = newdata.Width;
            Data.AttributesXml = newdata.AttributesXml;
            Data.VolumeShapeWKB = newdata.VolumeShapeWKB;
            Data.MosaicShapeWKB = newdata.MosaicShapeWKB;

            _Attributes = null;
            _VolumeShape = null;
            _MosaicShape = null;
            _VolumePosition = default;
            _MosaicPosition = default;

            if (shapeChanged)
                OnPropertyChanged("MosaicShape");
            if (widthChanged)
                OnPropertyChanged("Width");
            if (terminalChanged)
                OnPropertyChanged("Terminal");
            if (offEdgeChanged)
                OnPropertyChanged("OffEdge");
            if (typeChanged)
                OnPropertyChanged("TypeCode");
            if (closedChanged)
                OnPropertyChanged("Closed");
            if (parentChanged)
                OnPropertyChanged("ParentID");
            if (attributesChanged)
                OnPropertyChanged("Attributes");
        }

        private static bool ByteArraysEqual(byte[] a, byte[] b)
        {
            if (ReferenceEquals(a, b))
                return true;
            if (a is null || b is null || a.Length != b.Length)
                return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i])
                    return false;
            }

            return true;
        }


        /*
        public override void Delete()
        {
            DBACTION originalAction = this.DBAction; 
            this.DBAction = DBACTION.DELETE;

            bool success = Store.Locations.Save();
            if(!success)
            {
                //Write straight to data since we have an assert to check whether an object is being deleted, but
                //in this case we know it is ok
                this.Data.DBAction = originalAction;
            }


            if (this.ParentID.HasValue)
                Store.Structures.CheckForOrphan(this.ParentID.Value);
        }
        */

        bool IEquatable<ILocationReadOnly>.Equals(ILocationReadOnly other)
        {
            if (other is null)
                return false;

            return other.ID == (ulong)this.ID;
        }
    }
}
