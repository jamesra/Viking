using Viking.AnnotationServiceTypes.Interfaces;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Utils;
using WebAnnotationModel;
using Viking.AnnotationServiceTypes;

namespace WebAnnotationModel.Objects
{
    /// <summary>
    /// One traced object spanning sections. Locations live in Store.Locations by ParentID, not on this instance.
    /// </summary>
    public class StructureObj : AnnotationModelObjBaseWithParent<long, IStructure, StructureObj>, IDataObjectLinks<StructureLinkKey, StructureLinkObj>, IEquatable<StructureObj>, IStructureReadOnly
    {
        private readonly long _ID;
        public override long ID => _ID;

        private long? _ParentID;

        /// <summary>
        /// Parent structure ID, or null for a top-level structure. A change drops a cached
        /// <see cref="AnnotationModelObjBaseWithParent{KEY,SERVER_INTERFACE,THISTYPE}.Parent"/> that no longer matches;
        /// the assigned value is never rewritten. Set by UI reparenting, which marks DBAction UPDATE, and by the gRPC
        /// server-to-client updater inside <see cref="ApplyServerValues"/>, which does not.
        /// </summary>
        public override long? ParentID
        {
            get => _ParentID; 
            set
            {
                if (_ParentID != value)
                {
                    OnPropertyChanging(nameof(ParentID));

                    _ParentID = value;
                    DropCachedParentIfStale();

                    MarkLocalEdit(nameof(ParentID));
                    OnPropertyChanged(nameof(ParentID));
                }
            }
        }

        /// <summary>Immutable after construction. Change type by creating a new structure, not by assigning here.</summary>
        public long TypeID
        {
            get;
        }

        private uint? _Color;

        /// <summary>The <see cref="PaletteGeneration"/> <see cref="_Color"/> was cached under.</summary>
        private int _ColorGeneration;

        /// <summary>
        /// Per-cell color. Unset values use <see cref="ColorForId"/> so polygons, circles, and segmentation share one hue.
        /// </summary>
        public uint Color
        {
            get
            {
                if (_Color.HasValue == false || _ColorGeneration != PaletteGeneration)
                {
                    _Color = ColorForId(ID);
                    _ColorGeneration = PaletteGeneration;
                }

                return _Color.Value;
            }
            set
            {
                _Color = value;
                _ColorGeneration = PaletteGeneration;
            }
        }

        /// <summary>
        /// The 7 Okabe-Ito colours (Okabe and Ito 2008, "Color Universal Design") without black, which vanishes on TEM:
        /// orange, sky blue, bluish green, yellow, blue, vermillion, reddish purple. They stay distinct under the common
        /// forms of colour blindness.
        /// </summary>
        public static readonly IReadOnlyList<uint> OkabeItoColors =
            [0xFFE69F00, 0xFF56B4E9, 0xFF009E73, 0xFFF0E442, 0xFF0072B2, 0xFFD55E00, 0xFFCC79A7];

        private static bool _ColorBlindPalette;

        /// <summary>Bumped whenever <see cref="ColorBlindPalette"/> changes, so every cached <see cref="Color"/> is recomputed.</summary>
        private static int PaletteGeneration;

        /// <summary>
        /// When true, <see cref="ColorForId"/> picks from <see cref="OkabeItoColors"/> (the colour-blind preference, off by
        /// default). Changing it recolours every loaded structure the next time its colour is read, including a re-rolled
        /// colour, which is only kept in memory.
        /// </summary>
        public static bool ColorBlindPalette
        {
            get => _ColorBlindPalette;
            set
            {
                if (_ColorBlindPalette == value)
                    return;
                _ColorBlindPalette = value;
                System.Threading.Interlocked.Increment(ref PaletteGeneration);
            }
        }

        /// <summary>
        /// Packed ARGB for a cell, stable for one structure id. Location views, segmentation, and autoseg call this so a cell and its mask share one hue. The mask forces opaque alpha and a little blue so a zero hash stays visible.
        /// With <see cref="ColorBlindPalette"/> on, the same hash picks one of the <see cref="OkabeItoColors"/>.
        /// </summary>
        /// <summary>
        /// .NET Framework's 64-bit <c>string.GetHashCode</c>, written out so a cell's colour is the same in every process and on
        /// every runtime. Viking (x64, net48) has always coloured cells with it; on .NET Core and later the built-in hash is
        /// randomised per process, which gave the gRPC client new colours each session.
        /// </summary>
        public static int StableStringHash(string text)
        {
            unchecked
            {
                int hash1 = 5381;
                int hash2 = hash1;
                for (int i = 0; i < text.Length; i += 2)
                {
                    hash1 = ((hash1 << 5) + hash1) ^ text[i];
                    if (i + 1 >= text.Length)
                        break;
                    hash2 = ((hash2 << 5) + hash2) ^ text[i + 1];
                }

                return hash1 + (hash2 * 1566083941);
            }
        }

        public static uint ColorForId(long structureId)
        {
            int hash = StableStringHash(structureId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (!ColorBlindPalette)
                return (uint)hash | 0xFF0707FF;

            return OkabeItoColors[(int)((uint)hash % (uint)OkabeItoColors.Count)];
        }

        /// <summary>
        /// A random opaque packed ARGB color for display. The hue is uniform; saturation and brightness stay high so
        /// the color shows against grayscale TEM. Used to re-roll a cell's <see cref="Color"/>; it is never saved.
        /// </summary>
        /// <param name="random">Source of randomness. Not thread safe, so callers pass their own.</param>
        public static uint RandomColor(Random random)
        {
            if (random is null)
                throw new ArgumentNullException(nameof(random));

            const double saturation = 0.75;
            const double value = 0.95;
            double sector = random.NextDouble() * 6.0;
            int index = (int)sector % 6;
            double fraction = sector - Math.Floor(sector);
            double low = value * (1.0 - saturation);
            double falling = value * (1.0 - (saturation * fraction));
            double rising = value * (1.0 - (saturation * (1.0 - fraction)));
            (double r, double g, double b) = index switch
            {
                0 => (value, rising, low),
                1 => (falling, value, low),
                2 => (low, value, rising),
                3 => (low, falling, value),
                4 => (rising, low, value),
                _ => (value, low, falling),
            };
            return 0xFF000000u
                | ((uint)Math.Round(r * 255.0) << 16)
                | ((uint)Math.Round(g * 255.0) << 8)
                | (uint)Math.Round(b * 255.0);
        }


        /// <summary>
        /// The ID for newo bjects can change from a negative number to the number in the database.
        /// In this case make sure we always return the same hash code.  As a result this is called for each object only once.
        /// </summary>
        /// <returns></returns>
        protected override int GenerateHashCode()
        {
            return (int)(ID % int.MaxValue);
        }

        private string _Notes;
        public string Notes
        {
            get => _Notes;
            set
            {
                if (_Notes != value)
                {
                    OnPropertyChanging(nameof(Notes));
                    _Notes = value;
                    MarkLocalEdit(nameof(Notes));
                    OnPropertyChanged(nameof(Notes));
                }
            }
        }

        private bool _Verified;
        public bool Verified
        {
            get => _Verified;
            set
            {
                if (_Verified != value)
                {
                    OnPropertyChanging(nameof(Verified));
                    _Verified = value;
                    MarkLocalEdit(nameof(Verified));
                    OnPropertyChanged(nameof(Verified));
                }
            }
        }

        private double _Confidence;
        public double Confidence
        {
            get => _Confidence;
            set
            {
                if (_Confidence != value)
                {
                    OnPropertyChanging(nameof(Confidence));
                    _Confidence = value;
                    MarkLocalEdit(nameof(Confidence));
                    OnPropertyChanged(nameof(Confidence));
                }
            }
        }

        public ConcurrentObservableAttributeSet _Attributes { get; private set; }

        public Task<ObjAttribute[]> CopyAttributesAsync()
        {
            return _Attributes.CreateCopyAsync();
        }

        public ReadOnlyObservableCollection<ObjAttribute> Attributes => _Attributes.ReadOnlyObservable;

        /// <summary>
        /// Replaces the tags with the server's. Not a local edit: it leaves DBAction alone. Used by the gRPC converters
        /// and updater; user edits go through <see cref="EditAttributes"/>, <see cref="ToggleAttribute"/>,
        /// <see cref="AddAttributeAsync"/> and <see cref="RemoveAttributeAsync"/>.
        /// </summary>
        public Task SetAttributes(IEnumerable<ObjAttribute> attribs)
        {
            return _Attributes.SetAttributes(attribs);
        }

        /// <summary>
        /// Replaces the tags with the user's (the structure property page) and queues the structure for Save; tags that
        /// would be stored the same as the current ones are not an edit, as in the WCF client.
        /// </summary>
        public async Task EditAttributes(IEnumerable<ObjAttribute> attribs)
        {
            if (await _Attributes.ReplaceIfDifferentAsync(attribs))
                MarkLocalEdit(nameof(Attributes));
        }

        /// <summary>
        /// Adds the tag if the structure does not have it, otherwise removes it, and queues the structure for Save.
        /// </summary>
        /// <returns>True if the structure has the tag afterwards.</returns>
        public async Task<bool> ToggleAttribute(string tag, string value = null)
        {
            bool present = await _Attributes.ToggleAttribute(tag, value);
            MarkLocalEdit(nameof(Attributes));
            return present;
        }

        /// <summary>Adds a tag and queues the structure for Save; nothing changes if it already has a tag of that name.</summary>
        public async Task AddAttributeAsync(ObjAttribute attribute)
        {
            if (await _Attributes.AddAsync(attribute))
                MarkLocalEdit(nameof(Attributes));
        }

        /// <summary>Removes a tag and queues the structure for Save; nothing changes if it has no tag of that name.</summary>
        public async Task RemoveAttributeAsync(ObjAttribute attribute)
        {
            if (await _Attributes.RemoveAsync(attribute))
                MarkLocalEdit(nameof(Attributes));
        }

        private string _Label;
        public string Label
        {
            get => _Label;
            set
            {
                if (_Label != value)
                {
                    OnPropertyChanging(nameof(Label));
                    _Label = value;
                    //Refresh the tags
                    MarkLocalEdit(nameof(Label));
                    OnPropertyChanged(nameof(Label));
                }
            }
        }

        private string _Username;
        public string Username
        {
            get => _Username;
            internal set
            {
                if (_Username == value) 
                    return; 

                OnPropertyChanging(nameof(Username));
                _Username = value;
                //Refresh the tags
                MarkLocalEdit(nameof(Username));
                OnPropertyChanged(nameof(Username));
            }
        }

        private DateTime _LastModified;
        public DateTime LastModified
        {
            get => _LastModified;
            internal set
            {
                if (value == _LastModified)
                    return;

                OnPropertyChanging(nameof(LastModified));
                _LastModified = value; 
                OnPropertyChanged(nameof(LastModified));
            }
        }

        private DateTime _Created;
        public DateTime Created
        {
            get => _Created;
            internal set
            {
                if (value == _Created)
                    return;
                
                OnPropertyChanging(nameof(Created));
                _Created = value; 
                OnPropertyChanged(nameof(Created));
            }
        }

        private readonly ConcurrentObservableStructureLinkSet _Links = new ConcurrentObservableStructureLinkSet();

        private readonly SemaphoreSlim LinkLock = new SemaphoreSlim(1); 

        internal ReadOnlyObservableCollection<StructureLinkObj> Links => _Links.ReadOnlyObservable;

        public int NumLinks => Links.Count;

        /// <summary>
        /// This provides a copy of the links collection so there is no danger of another thread changing the collection while it is enumerated.
        /// </summary>
        public Task<StructureLinkObj[]> CopyLinksAsync()
        {
            return _Links.CreateCopyAsync();
        }

        /// <summary>
        /// Snapshot of structure links. Uses a sync lock, not <see cref="CopyLinksAsync"/>.
        /// </summary>
        public StructureLinkObj[] LinksCopy => _Links.CreateCopy();


        /// <summary>
        /// Allows LocationLinkStore to adjust the client after a link is created.
        /// Because Links is an observable collection all modifications must be syncronized
        /// </summary>
        /// <param name="ID"></param>
        public Task<bool> AddLinkAsync(StructureLinkObj ID)
        {
            return _Links.AddAsync(ID);
        }

        /// <summary>
        /// Adjust the client after a link is removed
        /// Because Links is an observable collection all modifications must be syncronized
        /// </summary>
        /// <param name="ID"></param>
        public Task<bool> RemoveLinkAsync(StructureLinkObj link)
        {
            return _Links.RemoveAsync(link.ID);
        }

        /// <summary>
        /// Adjust the client after a link is removed
        /// Because Links is an observable collection all modifications must be syncronized
        /// </summary>
        /// <param name="ID"></param>
        public Task<bool> RemoveLinkAsync(StructureLinkKey key)
        {
            return _Links.RemoveAsync(key);
        }

        public StructureObj()
        {
            //_ID = Store.Structures.NextKey();
            _Attributes = new ConcurrentObservableAttributeSet();
        }

        internal StructureObj(long typeid)
        {
            //_ID = Store.Structures.NextKey();
            TypeID = typeid;
            _Attributes = new ConcurrentObservableAttributeSet();
        }

        public StructureObj(long id, long typeid)
        {
            _ID = id;
            TypeID = typeid;
            _Attributes = new ConcurrentObservableAttributeSet();
        }

        public StructureObj(long id, StructureTypeObj type) : this(id, type.ID)
        {
            _Type = type;
        }

        /// <summary>
        /// Create a new, not-yet-persisted structure of the given type.  The server assigns the real ID
        /// when the structure is created (see IStructureStore.Create).
        /// </summary>
        public StructureObj(StructureTypeObj type) : this(type.ID)
        {
            _Type = type;
        }

        public StructureObj(IStructure data) : this(data.ID)
        {

            /*
            if (data.Links != null)
            {
                foreach (IStructureLink link in data.Links)
                {
                    Store.StructureLinks.GetOrAdd(new StructureLinkKey(link),
                                                  new Func<StructureLinkKey, StructureLinkObj>(l => { return new StructureLinkObj(link); }),
                                                  out bool added);
                }
            }
            */
        }

        private int Initialized = 0;

        public async Task InitializeAsync(IAnnotationStores stores, CancellationToken token)
        {
            if (Interlocked.Exchange(ref Initialized, 1) == 0)
            {
                _Type = await stores.StructureTypes.GetObjectByID(TypeID, token);

                List<Task> tasks = new List<Task>();
                if (ParentID.HasValue)
                    this.Parent = await stores.Structures.GetObjectByID(ParentID.Value, token); 
            }
        }
          
        /*
        protected static Task<StructureObj> CreateForType(IStructureType type)
        { 
            this.Data.ID = Store.Structures.GetTempKey();
            this.Data.TypeID = type.ID;
            Debug.Assert(type.ID >= 0);
            this.Data.Notes = "";
            this.Data.Confidence = 0.5;
            this.Data.ParentID = new long?();
            this.Data.Links = null;
        }
        */

        private StructureTypeObj _Type = null;

        /// <summary>
        /// Structure type from the table loaded at startup. gRPC conversion only sets TypeID, so this
        /// resolves the object from <see cref="Store.StructureTypes"/> on first access.
        /// </summary>
        public StructureTypeObj Type
        {
            get
            {
                if (_Type != null)
                    return _Type;

                if (!Store.IsInitialized || TypeID == 0)
                    return null;

                Store.StructureTypes.TryGetObjectByID(TypeID, out _Type);
                return _Type;
            }
            internal set => _Type = value;
        }

        /// <summary>
        /// The structure's attributes as XML, the form <see cref="ObjAttributeParser.ParseAttributes"/> reads back.
        /// Null when the structure has no attributes.
        /// </summary>
        public string TagsXML => _Attributes?.ReadOnlyObservable.ToXml();

        ulong IStructureReadOnly.ID => (ulong)ID;

        ulong? IStructureReadOnly.ParentID => (ulong?)ParentID ?? new ulong?();

        ulong IStructureReadOnly.TypeID => (ulong)TypeID;

        ICollection<IStructureLinkKey> IStructureReadOnly.Links => Links.Cast<IStructureLinkKey>().ToArray();

        IStructureTypeReadOnly IStructureReadOnly.Type => Type;

        IReadOnlyDictionary<string, string> IStructureReadOnly.Attributes => _Attributes.ReadOnlyObservable.ToDictionary(o => o.Name, o => o.Value);

        protected static event EventHandler OnCreate;
        protected void CallOnCreate()
        {
            //TODO, create notification
            //Viking.UI.State.MainThreadDispatcher.BeginInvoke(OnCreate, new object[] { this, null });
            OnCreate?.Invoke(this, null);
        }

        public new bool Equals(object obj)
        {
            if (obj is StructureObj other)
            {
                return Equals(other);
            }
            else if (obj is IStructureReadOnly Iother)
            {
                return Equals(Iother);
            }

            return base.Equals(obj);
        }

        public bool Equals(IStructureReadOnly other)
        {
            if (ReferenceEquals(other, null))
                return false;

            return (long)other.ID == this.ID;
        }

        public bool Equals(StructureObj other)
        {
            if (other is null)
                return false;

            return other.ID == this.ID;
        }
    }
}
