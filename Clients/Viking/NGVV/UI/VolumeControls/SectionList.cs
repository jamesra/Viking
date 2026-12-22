using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Viking.Common;
using Viking.UI.Forms;
using Viking.ViewModels;
using Viking.VolumeModel;

namespace Viking.UI.Controls
{
    [Viking.Common.SupportedUITypesAttribute(typeof(Section))]
    [Viking.Common.ExtensionTab("Sections", Viking.Common.TABCATEGORY.ACTION)]
    public partial class SectionList : Viking.UI.BaseClasses.DockingListControl
    {
        /// <summary>The viewer whose section the list follows (set on load, released when the handle goes).</summary>
        private SectionViewerControl? FollowedViewer;

        public SectionList()
        {
            InitializeComponent();

            this.Title = "Sections";
            this.ListItems.ShowPropertiesOnDoubleClick = false;
            this.HandleDestroyed += (s, e) => StopFollowingViewer();
        }

        private void SectionList_Load(object sender, EventArgs e)
        {
            if (UI.State.volume != null)
                this.ListItems.DisplayObjects(UI.State.volume.SectionViewModels.Values.ToArray() as IUIObject[]);

            // The list keeps the section being viewed selected and in view, so it follows + and - and every other
            // section change instead of staying at the first section.
            FollowedViewer = UI.State.ViewerControl;
            if (FollowedViewer is not null)
            {
                FollowedViewer.OnSectionChanged += OnViewerSectionChanged;
                if (FollowedViewer.Section is not null)
                    this.ListItems.ShowObject(FollowedViewer.Section);
            }
        }

        private void StopFollowingViewer()
        {
            if (FollowedViewer is not null)
                FollowedViewer.OnSectionChanged -= OnViewerSectionChanged;
            FollowedViewer = null;
        }

        /// <summary>Raised off the UI thread; the list is updated on its own thread.</summary>
        private Task OnViewerSectionChanged(object sender, SectionChangedEventArgs e, CancellationToken token)
        {
            if (token.IsCancellationRequested || e.NewSection is null || !this.IsHandleCreated || this.IsDisposed)
                return Task.CompletedTask;

            this.BeginInvoke(new Action(() => this.ListItems.ShowObject(e.NewSection)));
            return Task.CompletedTask;
        }

        protected override void OnObjectDoubleClick(IUIObject obj)
        {
            SectionViewModel? section = obj as SectionViewModel;
            Debug.Assert(section != null);

            SectionViewerForm.Show(section);
        }
    }
}
