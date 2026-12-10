using Viking.AnnotationServiceTypes.Interfaces;
using AnnotationService.Types;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using WebAnnotationModel.Objects;

namespace WebAnnotationModel
{
    public class StructureObj : WCFObjBaseWithParent<long, Structure, StructureObj>, IStructureReadOnly
    {
        public override long ID => Data.ID;

        public override long? ParentID
        {
            get => Data.ParentID;
            set
            {
                if (Data.ParentID != value)
                {
                    OnPropertyChanging("ParentID");

                    Data.ParentID = value;

                    SetDBActionForChange();
                    OnPropertyChanged("ParentID");
                }
            }
        }

        public long TypeID => Data.TypeID;

        private uint? _Color;

        /// <summary>The <see cref="PaletteGeneration"/> <see cref="_Color"/> was cached under.</summary>
        private int _ColorGeneration;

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
        protected override int GenerateHashCode() => (int)(ID % int.MaxValue);

        public string Notes
        {
            get => Data.Notes;
            set
            {
                if (Data.Notes != value)
                {
                    OnPropertyChanging("Notes");

                    Data.Notes = value;

                    SetDBActionForChange();
                    OnPropertyChanged("Notes");
                }
            }
        }

        public bool Verified
        {
            get => Data.Verified;
            set
            {
                if (Data.Verified != value)
                {
                    OnPropertyChanging("Verified");
                    Data.Verified = value;
                    SetDBActionForChange();
                    OnPropertyChanged("Verified");
                }
            }
        }

        public double Confidence
        {
            get => Data.Confidence;
            set
            {
                if (Confidence != value)
                {
                    OnPropertyChanging("Confidence");
                    Data.Confidence = value;
                    SetDBActionForChange();
                    OnPropertyChanged("Confidence");
                }
            }
        }

        private IEnumerable<ObjAttribute> _AttributesCache = null;

        public IEnumerable<ObjAttribute> Attributes
        {
            get
            {
                _AttributesCache ??= [.. ObjAttribute.Parse(Data.AttributesXml, "structure", Data.ID)];
                return _AttributesCache;
            }
            set
            {
                if (Data.AttributesXml is null && value is null)
                    return;

                _AttributesCache = value;

                string xmlstring = ObjAttribute.ToXml(value);

                if (Data.AttributesXml != xmlstring)
                {
                    OnPropertyChanging("Attributes");

                    Data.AttributesXml = xmlstring;

                    //Refresh the tags
                    SetDBActionForChange();
                    OnPropertyChanged("Attributes");
                }
            }
        }

        /// <summary>
        /// Add the specified name to the attributes if it does not exists, removes it 
        /// </summary>
        /// <param name="tag"></param>
        public bool ToggleAttribute(string tag, string value = null)
        {
            //ObjAttribute attrib = new ObjAttribute(tag, value);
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

        public string Label
        {
            get => Data.Label;
            set
            {
                if (Label != value)
                {
                    OnPropertyChanging("Label");
                    Data.Label = value;
                    //Refresh the tags
                    SetDBActionForChange();
                    OnPropertyChanged("Label");
                }
            }
        }

        public string Username => Data.Username;

        private readonly object LinksLock = new();
        private ObservableCollection<StructureLinkObj> _Links = null;
        internal ObservableCollection<StructureLinkObj> Links
        {
            get
            {
                lock (LinksLock)
                {
                    if (_Links is null)
                    {
                        if (Data.Links != null)
                        {
                            StructureLinkKey[] keys = [.. Data.Links.Select(l => new StructureLinkKey(l))];

                            List<StructureLinkObj> linkArray = new(Data.Links.Length);
                            //Initialize from the Data object
                            foreach (StructureLink link in Data.Links)
                            {
                                Debug.Assert(link != null);
                                //Add it if it doesn't exist, otherwise get the official version
                                StructureLinkObj linkObj = Store.StructureLinks.GetOrAdd(new StructureLinkKey(link),
                                                                                         new Func<StructureLinkKey, StructureLinkObj>(key => new StructureLinkObj(link)),
                                                                                         out bool added); //This call will fire events that add the link to this.Links if it is new to the local store
                                Debug.Assert(linkObj != null, "If structureObj has the value the store should have the value.   Does it link to itself?");
                                linkArray.Add(linkObj);
                            }

                            _Links = new ObservableCollection<StructureLinkObj>(linkArray);
                        }
                        else
                        {
                            _Links = [];
                        }

                        _Links.CollectionChanged += this.OnLinksChanged;
                    }

                    return _Links;
                }
            }
        }

        public int NumLinks
        {
            get
            {
                lock (LinksLock)
                {
                    return Data.Links is null ? 0 : Data.Links.Length;
                }
            }
        }

        /// <summary>
        /// This provides a copy of the links collection so there is no danger of another thread changing the collection while it is enumerated.
        /// </summary>
        public StructureLinkObj[] LinksCopy
        {
            get
            {
                lock (LinksLock)
                {
                    if (NumLinks == 0)
                        return [];

                    StructureLinkObj[] copy = new StructureLinkObj[Links.Count];

                    Links.CopyTo(copy, 0);
                    return copy;
                }
            }
        }

        private void OnLinksChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            lock (LinksLock)
            {
                //Update the underlying object we will send to the server]
                Data.Links = [.. _Links.Select(l => l.GetData())];
            }

            SetDBActionForChange();
        }

        /// <summary>
        /// Allows LocationLinkStore to adjust the client after a link is created.
        /// Because Links is an observable collection all modifications must be syncronized
        /// </summary>
        /// <param name="ID"></param>
        internal void AddLink(StructureLinkObj ID)
        {
            lock (LinksLock)
            {
                if (Links.Contains(ID))
                    return;

                Links.Add(ID);
            }
        }

        /// <summary>
        /// Adjust the client after a link is removed
        /// Because Links is an observable collection all modifications must be syncronized
        /// </summary>
        /// <param name="ID"></param>
        internal void RemoveLink(StructureLinkObj link) => RemoveLink(link.ID);

        /// <summary>
        /// Adjust the client after a link is removed
        /// Because Links is an observable collection all modifications must be syncronized
        /// </summary>
        /// <param name="ID"></param>
        internal void RemoveLink(StructureLinkKey key)
        {
            lock (LinksLock)
            {
                StructureLinkObj LinkToRemove = Links.FirstOrDefault(link => link.SourceID == key.SourceID && link.TargetID == key.TargetID);
                if (LinkToRemove is null)
                    return;

                Links.Remove(LinkToRemove);
            }
        }

        /*
        public StructureLink[] Links
        {
            get { return Data.Links; }
        }

        /// <summary>
        /// Adjust the client after a link is created
        /// </summary>
        /// <param name="ID"></param>
        public void AddLink(StructureLink link)
        {
            List<StructureLink> listLinks = Data.Links.ToList<StructureLink>();
            listLinks.Add(link);
            Data.Links = listLinks.ToArray();
        }

        /// <summary>
        /// Adjust the client after a link is removed
        /// </summary>
        /// <param name="ID"></param>
        public void RemoveLink(StructureLink link)
        {
            List<StructureLink> listLinks = Data.Links.ToList<StructureLink>();
            for(int i = 0; i < listLinks.Count; i++)
            {
                StructureLink item = listLinks[i]; 
                if(item.SourceID == link.SourceID && item.TargetID == link.TargetID)
                {
                    listLinks.RemoveAt(i);
                    i--; 
                }
            }
            Data.Links = listLinks.ToArray();
        }*/

        public StructureObj()
        {

        }

        public StructureObj(StructureTypeObj type)
        {
            this.Data = new Structure();
            InitNewData(type);
        }

        public StructureObj(Structure data)
        {
            this.Data = data;

            if (data.Links != null)
            {
                foreach (StructureLink link in data.Links)
                {
                    Store.StructureLinks.GetOrAdd(new StructureLinkKey(link),
                                                  new Func<StructureLinkKey, StructureLinkObj>(l => new StructureLinkObj(link)),
                                                  out bool added);
                }
            }
        }



        protected void InitNewData(StructureTypeObj type)
        {
            this.Data.DBAction = AnnotationService.Types.DBACTION.INSERT;

            this.Data.ID = Store.Structures.GetTempKey();
            this.Data.TypeID = type.ID;
            Debug.Assert(type.ID >= 0);
            this.Data.Notes = "";
            this.Data.Confidence = 0.5;
            this.Data.ParentID = new long?();
            this.Data.Links = null;
        }

        private StructureTypeObj _Type = null;
        public StructureTypeObj Type
        {
            get
            {
                _Type ??= Store.StructureTypes.GetObjectByID(Data.TypeID);
                return _Type;
            }
            set
            {
                Debug.Assert(value != null);
                if (value.ID == Data.TypeID)
                    return;

                if (value != null)
                {
                    OnPropertyChanging("Type");
                    Data.TypeID = value.ID;
                    _Type = value;

                    SetDBActionForChange();

                    OnPropertyChanged("Type");
                }
            }
        }

        ulong IStructureReadOnly.ID => (ulong)this.ID;

        ulong? IStructureReadOnly.ParentID => this.ParentID.HasValue ? new ulong?((ulong)ParentID.Value) : new ulong?();

        ulong IStructureReadOnly.TypeID => (ulong)this.TypeID;

        ICollection<IStructureLink> IStructureReadOnly.Links => [.. this.Links.Select(sl => (IStructureLink)sl)];

        IStructureTypeReadOnly IStructureReadOnly.Type => this.Type;

        /// <summary>
        /// The structure's attributes as the raw XML the server sent, the same text <see cref="Attributes"/> parses.
        /// Null when no attribute XML has been set (a new structure, or all attributes removed); the WCF server sends an
        /// empty string for a structure with no tags.
        /// </summary>
        public string TagsXML => Data.AttributesXml;

        protected override StructureObj OnMissingParent() => Store.Structures.GetObjectByID(ParentID.Value, true);

        /// <summary>
        /// Merges a server/store <see cref="Structure"/> into this object and raises named change events only for
        /// fields that differ. Does not call <see cref="WCFObjBase{T}.Update"/> (that used to fire an empty property
        /// name and force every label to rebuild). Called by the structure store's <c>InternalUpdate</c>.
        /// </summary>
        internal override void Update(Structure newdata)
        {
            Debug.Assert(Data.ID == newdata.ID);
            Data.DBAction = AnnotationService.Types.DBACTION.NONE;

            if (Data.ParentID != newdata.ParentID)
            {
                OnPropertyChanging("ParentID");
                ClearCachedParent();
                Data.ParentID = newdata.ParentID;
                OnPropertyChanged("ParentID");
            }

            if (Data.TypeID != newdata.TypeID)
            {
                OnPropertyChanging("Type");
                Data.TypeID = newdata.TypeID;
                _Type = null;
                OnPropertyChanged("Type");
            }

            if (!string.Equals(Data.Notes, newdata.Notes, StringComparison.Ordinal))
            {
                OnPropertyChanging("Notes");
                Data.Notes = newdata.Notes;
                OnPropertyChanged("Notes");
            }

            if (Data.Verified != newdata.Verified)
            {
                OnPropertyChanging("Verified");
                Data.Verified = newdata.Verified;
                OnPropertyChanged("Verified");
            }

            if (Data.Confidence != newdata.Confidence)
            {
                OnPropertyChanging("Confidence");
                Data.Confidence = newdata.Confidence;
                OnPropertyChanged("Confidence");
            }

            if (!string.Equals(Data.AttributesXml, newdata.AttributesXml, StringComparison.Ordinal))
            {
                OnPropertyChanging("Attributes");
                Data.AttributesXml = newdata.AttributesXml;
                _AttributesCache = null;
                OnPropertyChanged("Attributes");
            }

            if (!string.Equals(Data.Label, newdata.Label, StringComparison.Ordinal))
            {
                OnPropertyChanging("Label");
                Data.Label = newdata.Label;
                OnPropertyChanged("Label");
            }

            Data.Username = newdata.Username;
            Data.ChildIDs = newdata.ChildIDs;

            // Links are refreshed from the structure-link store; replace the cached payload and drop the lazy collection
            // so the next Links get rebuilds from Data.Links.
            if (!ReferenceEquals(Data.Links, newdata.Links))
            {
                lock (LinksLock)
                {
                    if (_Links != null)
                        _Links.CollectionChanged -= OnLinksChanged;
                    _Links = null;
                }

                Data.Links = newdata.Links;
            }
        }

        public bool Equals(IStructureReadOnly other)
        {
            if (other is null)
                return false;

            return (long)other.ID == this.ID;
        }
    }
}
