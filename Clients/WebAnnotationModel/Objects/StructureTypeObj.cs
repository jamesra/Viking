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
    public class StructureTypeObj : WCFObjBaseWithParent<long, StructureType, StructureTypeObj>, IStructureTypeReadOnly
    {
        public override long ID => Data.ID;

        ulong IStructureTypeReadOnly.ID => (ulong)this.ID;
        ulong? IStructureTypeReadOnly.ParentID => this.ParentID.HasValue ? new ulong?((ulong)ParentID.Value) : new ulong?();

        string[] IStructureTypeReadOnly.Tags => this.Data.Tags;

        /// <summary>
        /// The ID for newo bjects can change from a negative number to the number in the database.
        /// In this case make sure we always return the same hash code.
        /// </summary>
        /// <returns></returns>
        protected override int GenerateHashCode() => (int)(ID % int.MaxValue);

        public override long? ParentID
        {
            get => Data.ParentID;
            set => Data.ParentID = value;
        }

        public override string ToString() => this.Name;

        public string Name
        {
            get => Data.Name;
            set
            {
                OnPropertyChanging("Name");
                Data.Name = value;
                SetDBActionForChange();
                OnPropertyChanged("Name");
            }
        }

        public string Notes
        {
            get => Data.Notes;
            set
            {
                OnPropertyChanging("Notes");
                Data.Notes = value;
                SetDBActionForChange();
                OnPropertyChanged("Notes");
            }
        }

        /// <summary>
        /// ARGB color of the structure type. The WCF data stores it as a signed <c>int</c>, so colors with
        /// alpha 0x80 or higher are negative there. Assigning the current value is a no-op: no change events
        /// and no <see cref="DBACTION.UPDATE"/>.
        /// </summary>
        public uint Color
        {
            get => (uint)Data.Color;
            set
            {
                //Compare as uint: int == uint widens both to long, so a negative stored color never equals itself
                if ((uint)Data.Color == value)
                    return;
                OnPropertyChanging("Color");
                Data.Color = (int)value;
                SetDBActionForChange();
                OnPropertyChanged("Color");
            }
        }

        public string Code
        {
            get => Data.Code;
            set
            {
                OnPropertyChanging("Code");
                Data.Code = value;
                SetDBActionForChange();
                OnPropertyChanged("Code");
            }
        }

        /// <summary>
        /// Who created the type, as the server reports it; null from a server that does not send it. Reviewers and this
        /// user may change the type (review q001403/q001984).
        /// </summary>
        public string Username => Data.Username;

        /// <summary>
        /// True for a type no longer offered for new structures (review q002050); existing structures keep showing it.
        /// False from a server that does not send it.
        /// </summary>
        public bool Obsolete => Data.Obsolete;

        /// <summary>The types to offer when choosing a type for a new structure: <paramref name="types"/> without obsolete ones.</summary>
        public static IEnumerable<StructureTypeObj> OfferedForNewStructures(IEnumerable<StructureTypeObj> types) =>
            types.Where(t => t is not null && !t.Obsolete);

        public StructureTypeObj()
        {
            this.Data ??= new StructureType();

            this.Data.DBAction = AnnotationService.Types.DBACTION.INSERT;
            this.Data.Name = "New Structure Type";
            this.Data.MarkupType = "Point";
            this.Data.ID = Store.StructureTypes.GetTempKey();
            this.Data.Tags = [];
            this.Data.StructureTags = [];
            this.Data.Code = "NoCode";
        }

        public StructureTypeObj(StructureType data)
        {
            this.Data = data;
            this.Data.Code = this.Data.Code.Trim();

            if (data.PermittedLinks != null)
            {
                foreach (PermittedStructureLink link in data.PermittedLinks)
                {
                    Store.PermittedStructureLinks.GetOrAdd(new PermittedStructureLinkKey(link),
                                                  new Func<PermittedStructureLinkKey, PermittedStructureLinkObj>(l => new PermittedStructureLinkObj(link)),
                                                  out bool added);
                }
            }
        }

        public StructureTypeObj(StructureTypeObj parent) : this()
        {
            this.Data ??= new StructureType();

            if (parent != null)
            {
                this.Data.ParentID = parent.ID;
            }
        }

        protected override StructureTypeObj OnMissingParent() => Store.StructureTypes.GetObjectByID(this.ParentID.Value, true);

        /// <summary>
        /// Takes the server's copy (Revert, or discarding unsaved F7 edits): the type is no longer pending, so the store
        /// drops it from the next save and the close prompt stops counting it, and the fields the F7 window shows
        /// refresh. The base replaced the data without either.
        /// </summary>
        internal override void Update(StructureType newdata)
        {
            newdata.Code = newdata.Code?.Trim(); // as the constructor does
            base.Update(newdata);
            DBAction = AnnotationService.Types.DBACTION.NONE;
            OnPropertyChanged(nameof(Name));
            OnPropertyChanged(nameof(Code));
            OnPropertyChanged(nameof(Notes));
            OnPropertyChanged(nameof(Color));
            OnPropertyChanged(nameof(ParentID));
        }

        private readonly object LinksLock = new();
        private ObservableCollection<PermittedStructureLinkObj> _PermittedLinks = null;
        public ObservableCollection<PermittedStructureLinkObj> PermittedLinks
        {
            get
            {
                lock (LinksLock)
                {
                    if (_PermittedLinks is null)
                    {
                        if (Data.PermittedLinks != null)
                        {
                            PermittedStructureLinkKey[] keys = [.. Data.PermittedLinks.Select(l => new PermittedStructureLinkKey(l))];

                            List<PermittedStructureLinkObj> linkArray = new(Data.PermittedLinks.Length);
                            //Initialize from the Data object
                            foreach (var link in Data.PermittedLinks)
                            {
                                Debug.Assert(link != null);
                                //Add it if it doesn't exist, otherwise get the official version
                                PermittedStructureLinkObj linkObj = Store.PermittedStructureLinks.GetOrAdd(new PermittedStructureLinkKey(link),
                                                                                         new Func<PermittedStructureLinkKey, PermittedStructureLinkObj>(key => new PermittedStructureLinkObj(link)),
                                                                                         out bool added); //This call will fire events that add the link to this.Links if it is new to the local store
                                Debug.Assert(linkObj != null, "If structureObj has the value the store should have the value.   Does it link to itself?");
                                linkArray.Add(linkObj);
                            }

                            _PermittedLinks = new ObservableCollection<PermittedStructureLinkObj>(linkArray);
                        }
                        else
                        {
                            _PermittedLinks = [];
                        }

                        _PermittedLinks.CollectionChanged += this.OnPermittedLinksChanged;
                    }

                    return _PermittedLinks;
                }
            }
        }

        public long[] PermittedLinkSourceTypes => [.. PermittedLinks.Where(pl => pl.TargetTypeID == this.ID && pl.Bidirectional == false).Select(pl => pl.SourceTypeID)];

        public long[] PermittedLinkTargetTypes => [.. PermittedLinks.Where(pl => pl.SourceTypeID == this.ID && pl.Bidirectional == false).Select(pl => pl.TargetTypeID)];

        public long[] PermittedLinkBidirectionalTypes => [.. PermittedLinks.Where(pl => (pl.SourceTypeID == this.ID || pl.TargetTypeID == this.ID) && pl.Bidirectional == true).Select(pl => pl.SourceTypeID == this.ID ? pl.TargetTypeID : pl.SourceTypeID)];


        private void OnPermittedLinksChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            lock (LinksLock)
            {
                //Update the underlying object we will send to the server]
                Data.PermittedLinks = [.. _PermittedLinks.Select(l => l.GetData())];
            }

            SetDBActionForChange();

            OnPropertyChanged("PermittedLinkSourceTypes");
            OnPropertyChanged("PermittedLinkTargetTypes");
            OnPropertyChanged("PermittedLinkBidirectionalTypes");
        }

        /// <summary>
        /// Allows LocationLinkStore to adjust the client after a link is created.
        /// Because Links is an observable collection all modifications must be syncronized
        /// </summary>
        /// <param name="ID"></param>
        internal bool TryAddPermittedLink(PermittedStructureLinkObj ID)
        {
            lock (LinksLock)
            {
                if (PermittedLinks.Contains(ID))
                    return false;

                PermittedLinks.Add(ID);
                return false;
            }
        }

        /// <summary>
        /// Adjust the client after a link is removed
        /// Because Links is an observable collection all modifications must be syncronized
        /// </summary>
        /// <param name="ID"></param>
        internal bool TryRemovePermittedLink(PermittedStructureLinkObj link) => TryRemovePermittedLink(link.ID);

        /// <summary>
        /// Adjust the client after a link is removed
        /// Because Links is an observable collection all modifications must be syncronized
        /// </summary>
        /// <param name="ID"></param>
        internal bool TryRemovePermittedLink(PermittedStructureLinkKey key)
        {
            lock (LinksLock)
            {
                PermittedStructureLinkObj LinkToRemove = PermittedLinks.FirstOrDefault(link => link.SourceTypeID == key.SourceTypeID && link.TargetTypeID == key.TargetTypeID);
                if (LinkToRemove is null)
                    return false;

                PermittedLinks.Remove(LinkToRemove);
                return true;
            }
        }

        public bool Equals(IStructureTypeReadOnly other)
        {
            if (other is null)
                return false;

            return other.ID == (ulong)this.ID;
        }

        /*
        public override void Delete()
        {
            StructureTypeObj OriginalParent = this.Parent;
            this.Parent = null;

            DBACTION originalAction = this.DBAction;
            this.DBAction = DBACTION.DELETE;

            bool success = Store.StructureTypes.Save();
            if (!success)
            {
                //Write straight to data since we have an assert to check whether an object is being deleted, but
                //in this case we know it is ok
                this.Data.DBAction = originalAction;
                this.Parent = OriginalParent;
            }
            
            Viking.UI.State.SelectedObject = null;             
        }
         */

    }
}
