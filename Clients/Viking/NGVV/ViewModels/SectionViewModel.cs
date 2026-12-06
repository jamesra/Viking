using System;
using System.Linq;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;
using Viking.Common;
using Viking.Common.UI;
using Viking.UI.WPF.PropertyPages;
using Viking.VolumeModel;
using System.Windows.Forms;

namespace Viking.ViewModels
{
    /// <summary>
    /// Encapsulates a section within the UI
    /// </summary>
    public class SectionViewModel(VolumeViewModel Volume, Section section) : IUIObject, INotifyPropertyChanged, IContextMenu
    {
        public readonly Section section = section;

        /// <summary>
        /// Fires when the transform used to render the section changes
        /// </summary>
        public event Viking.Common.TransformChangedEventHandler? TransformChanged;

        public event PropertyChangedEventHandler? PropertyChanged;


        [Column("Name")]
        public string Name => section.Name;

        [Column("Number")]
        public int Number => section.Number;

        /// <summary>
        /// Section notes for the Sections list. VikingXML often stores RTF; show plain text.
        /// </summary>
        [Column("Comments")]
        public string Comments => ToPlainTextNotes(section.Notes);

        /// <summary>Raw notes (may be RTF) for property pages and editors.</summary>
        public string Notes => section.Notes;

        /// <summary>
        /// Converts RTF notes to plain text for list columns. Non-RTF strings pass through.
        /// </summary>
        internal static string ToPlainTextNotes(string notes)
        {
            if (string.IsNullOrWhiteSpace(notes))
                return "";

            string trimmed = notes.TrimStart();
            if (!trimmed.StartsWith(@"{\rtf", StringComparison.OrdinalIgnoreCase))
                return notes.Trim();

            try
            {
                using var box = new RichTextBox { Rtf = notes };
                return (box.Text ?? "").Trim();
            }
            catch (ArgumentException)
            {
                return notes.Trim();
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                return notes.Trim();
            }
        }

        public string Path => section.Path;

        public string SubPath => section.SectionSubPath;

        public override string ToString() => section.ToString();

        public string DefaultChannel => section.DefaultChannel;
        public IList<string> Channels => section.Channels;

        public string DefaultPyramidTransform => section.DefaultPyramidTransform;
        public string DefaultPyramid => section.DefaultPyramid;
        public List<string> TilesetNames => section.TilesetNames;
        public List<string> PyramidTransformNames => section.PyramidTransformNames;
        public SortedList<string, Pyramid> ImagePyramids => section.ImagePyramids;

        /// <summary>
        /// The channels this section draws: its own set (the section's Channels tab), else the volume's default set
        /// (Section → Setup Channels...), else its active channel in greyscale. Never empty.
        /// </summary>
        public ChannelInfo[] ChannelInfoArray
        {
            get
            {
                if (Viking.Demo.RecordingOverrides.Active && Viking.Demo.RecordingOverrides.Channels is { Length: > 0 } recorded)
                    return recorded;

                if (section.ChannelInfoArray is null || section.ChannelInfoArray.Length == 0)
                {
                    // Setup Channels... sets the volume's default; this getter never returned it, so it had no effect.
                    ChannelInfo[]? volumeDefault = VolumeViewModel?.DefaultChannels;
                    if (volumeDefault is { Length: > 0 })
                        return volumeDefault;

                    ChannelInfo channel = new()
                    {
                        ChannelName = this.ActiveChannel,
                        SectionSource = ChannelInfo.SectionInfo.FIXED,
                        FixedSectionNumber = this.section.Number
                    };
                    return [channel];
                }
                return section.ChannelInfoArray;
            }
            set
            {
                section.ChannelInfoArray = value;
                System.Diagnostics.Trace.WriteLine($"Section {section.Number}: ChannelInfoArray set to {value?.Length ?? 0} channels", "SectionViewModel");
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ChannelInfoArray)));
            }
        }

        /// <summary>
        /// The names of all channels supported by this section
        /// </summary>
        public List<string> ChannelNames => section.ChannelNames;

        #region Reference Sections

        public bool ReferenceSectionsWereSet = false;

        /// <summary>
        /// Fires when one of the reference sections has been changed
        /// </summary>
        public event ReferenceSectionChangedEventHandler? OnReferenceSectionChanged;

        /// <summary>
        /// Pointer to a section above this one, user configurable to point to a properly registered section suitable as a reference
        /// </summary>
        private Section _ReferenceSectionAbove;

        public Section ReferenceSectionAbove
        {
            get
            {
                //We want the user to be able to set the reference section to null, so only update the reference sections if we haven't initialized them
                if (false == ReferenceSectionsWereSet)
                {
                    this._ReferenceSectionAbove = section.volume.GetReferenceSectionAbove(section);
                    this._ReferenceSectionBelow = section.volume.GetReferenceSectionBelow(section);
                    ReferenceSectionsWereSet = true;
                }

                return _ReferenceSectionAbove;
            }

            set
            {
                bool SendEvent = false;
                Debug.Assert(section != value);
                if (section == value)
                    return;

                Section _oldReference = this._ReferenceSectionAbove;

                //See if the new section is really above us
                if (value != null)
                {
                    Debug.Assert(section.Number < value.Number);
                }

                if (this._ReferenceSectionAbove != value)
                    SendEvent = true;

                this._ReferenceSectionAbove = value;
                ReferenceSectionsWereSet = true;

                if (SendEvent && OnReferenceSectionChanged != null)
                {
                    OnReferenceSectionChanged(this, new ReferenceSectionChangedEventArgs(this,
                                                                                         _oldReference is null ? new long?() : _oldReference.Number,
                                                                                         value is null ? new long?() : value.Number));
                }
            }
        }

        /// <summary>
        /// Pointer to a section below this one, user configurable to point to a properly registered section suitable as a reference
        /// </summary>
        private Section? _ReferenceSectionBelow = null;

        public Section ReferenceSectionBelow
        {
            get
            {
                //We want the user to be able to set the reference section to null, so only update the reference sections if we haven't initialized them
                if (false == ReferenceSectionsWereSet)
                {
                    this._ReferenceSectionAbove = section.volume.GetReferenceSectionAbove(section);
                    this._ReferenceSectionBelow = section.volume.GetReferenceSectionBelow(section);
                    ReferenceSectionsWereSet = true;
                }

                return _ReferenceSectionBelow;
            }

            set
            {
                bool SendEvent = false;
                Debug.Assert(section != value);
                if (section == value)
                    return;

                Section? _oldReference = this._ReferenceSectionBelow;

                //See if the new section is really below us
                if (value != null)
                {
                    Debug.Assert(section.Number > value.Number);
                }

                if (this._ReferenceSectionBelow != value)
                    SendEvent = true;

                this._ReferenceSectionBelow = value;
                ReferenceSectionsWereSet = true;

                if (SendEvent && OnReferenceSectionChanged != null)
                {
                    OnReferenceSectionChanged(this, new ReferenceSectionChangedEventArgs(this,
                                                                                         _oldReference is null ? new long?() : _oldReference.Number,
                                                                                         value is null ? new long?() : value.Number));
                }
            }
        }

        #endregion

        private readonly VolumeViewModel _VolumeViewModel = Volume;
        public VolumeViewModel VolumeViewModel => _VolumeViewModel;

        #region IUIObject Members

        void IUIObjectBasic.ShowProperties() => ShowPropertiesWindow();

        public System.Windows.Forms.ContextMenuStrip ContextMenu
        {
            get
            {
                System.Windows.Forms.ContextMenuStrip menu = new();
                ToolStripMenuItem propertiesItem = new("Properties");
                propertiesItem.Click += ContextMenu_OnProperties;
                menu.Items.Add(propertiesItem);
                return menu;
            }
        }

        string IUIObjectBasic.ToolTip => this.ToString();

        void IUIObjectBasic.Save()
        {
            //There is no backing store for the section
            return;
        }

        event System.ComponentModel.PropertyChangedEventHandler IUIObject.ValueChanged { add { } remove { } }

        event EventHandler IUIObject.BeforeDelete { add { } remove { } }

        event EventHandler IUIObject.AfterDelete { add { } remove { } }

        event EventHandler IUIObject.BeforeSave { add { } remove { } }

        event EventHandler IUIObject.AfterSave { add { } remove { } }

        event System.Collections.Specialized.NotifyCollectionChangedEventHandler IUIObject.ChildChanged { add { } remove { } }

        event PropertyChangedEventHandler INotifyPropertyChanged.PropertyChanged
        {
            add => throw new NotImplementedException();

            remove => throw new NotImplementedException();
        }

        System.Drawing.Image IUIObject.SmallThumbnail => throw new NotImplementedException();

        Type[] IUIObject.AssignableParentTypes => [];

        void IUIObject.SetParent(IUIObject? parent) => throw new NotImplementedException();

        Viking.UI.Controls.GenericTreeNode IUIObject.CreateNode() => throw new NotImplementedException();

        int IUIObject.TreeImageIndex => throw new NotImplementedException();

        int IUIObject.TreeSelectedImageIndex => throw new NotImplementedException();

        #endregion


        protected void ContextMenu_OnProperties(object sender, EventArgs e) => ShowPropertiesWindow();
        private void ShowPropertiesWindow() => PropertySheetService.ShowDialog(this);

        public async Task PrepareTransform(string transform) => await this.section.PrepareTransform(transform);

        public IVolumeToSectionTransform ActiveSectionToVolumeTransform => this._VolumeViewModel.GetSectionToVolumeTransform(this.section.Number);


        /// <summary>
        /// Determines which transform should be used when rendering the section
        /// </summary>
        protected string _ActiveTileTransform;
        public string ActiveTileTransform
        {
            get => _ActiveTileTransform;
            set
            {
                bool NewValue = _ActiveTileTransform != value;
                if (NewValue)
                {
                    string OldTransform = _ActiveTileTransform;
                    _ActiveTileTransform = value;
                    if (TransformChanged != null && NewValue)
                    {
                        TransformChanged(this, new TransformChangedEventArgs(_ActiveTileTransform, OldTransform));
                    }
                }
            }
        }

        /// <summary>
        /// Currently selected tileset 
        /// </summary>
        protected string _ActiveChannel;
        public string ActiveChannel
        {
            get => _ActiveChannel;
            set
            {
                bool NewValue = value != _ActiveChannel;
                if (NewValue)
                {
                    _ActiveChannel = value;
                    RaisePropertyChanged();
                }
            }
        }

        private void RaisePropertyChanged([System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        /// <summary>
        /// The section <paramref name="channel"/> takes its images from, or null when there is none: an ABOVE or BELOW
        /// channel with no reference section on that side (the first or last section, or the user cleared it), or a
        /// FIXED channel whose section the volume does not have.
        /// </summary>
        public Section GetSectionToDrawForChannel(ChannelInfo channel)
        {
            Section? sectionToDraw = null;

            switch (channel.SectionSource)
            {
                case ChannelInfo.SectionInfo.SELECTED:
                    sectionToDraw = this.section;
                    break;
                case ChannelInfo.SectionInfo.ABOVE:
                    sectionToDraw = this.ReferenceSectionAbove;
                    break;
                case ChannelInfo.SectionInfo.BELOW:
                    sectionToDraw = this.ReferenceSectionBelow;
                    break;
                case ChannelInfo.SectionInfo.FIXED:
                    if (!channel.FixedSectionNumber.HasValue) break;
                    int SectionNumber = channel.FixedSectionNumber.Value;
                    sectionToDraw = false == UI.State.volume.SectionViewModels.ContainsKey(SectionNumber)
                        ? null
                        : UI.State.volume.SectionViewModels[SectionNumber].section;

                    break;
            }

            return sectionToDraw;
        }

        /// <summary>
        /// The channels this section draws (<see cref="ChannelInfoArray"/>), each with the section its images come from.
        /// Channels with no section (see <see cref="GetSectionToDrawForChannel"/>) are left out, as drawing leaves them
        /// out. Lazy: each channel's section is looked up as the result is enumerated.
        /// </summary>
        public IEnumerable<(ChannelInfo Channel, Section Section)> ChannelSectionsToDraw() =>
            ChannelSections.SkipMissing(ChannelInfoArray, GetSectionToDrawForChannel);

    }
}
