using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;
using Viking.AnnotationServiceTypes;
using Viking.Common;
using WebAnnotation.ViewModel;
using WebAnnotationModel;

namespace WebAnnotation.View
{
    public class LocationLink_CanvasContextMenuView : IProvideContextMenus
    {
        public LocationLink_CanvasContextMenuView()
        {
        }

        private static WebAnnotation.UI.SplitStructuresForm? SplitForm = null;
        protected async void ContextMenu_OnSplit(object sender, EventArgs e)
        {
            if (SplitForm is not null || sender is not ToolStripMenuItem { Tag: LocationLinkKey linkKey })
                return;

            SplitForm = new WebAnnotation.UI.SplitStructuresForm
            {
                SplitID = linkKey.A,
                KeepID = linkKey.B
            };
            SplitForm.FormClosed += OnSplitFormClosed;
            SplitForm.Show();

            // Keep the end with more locations (q000967); one fetch of the structure's locations from the server.
            WebAnnotation.UI.SplitStructuresForm form = SplitForm;
            try
            {
                long? structureID = Store.Locations.TryGetObjectByID(linkKey.A, out WebAnnotationModel.Objects.LocationObj endA)
                    ? endA.ParentID
                    : (await Store.Locations.GetObjectByID(linkKey.A))?.ParentID;
                if (!structureID.HasValue)
                    return;

                Dictionary<long, IEnumerable<long>> links = [];
                foreach (WebAnnotationModel.Objects.LocationObj loc in await Store.Locations.GetStructureLocations(structureID.Value, QueryTargets.Server))
                    links[loc.ID] = loc.LinksCopy;

                (long keep, long split) = WebAnnotation.UI.SplitSides.Choose(linkKey.A, linkKey.B, links);
                // Only if the user has not typed in the boxes meanwhile and the window is still open.
                if (!form.IsDisposed && ReferenceEquals(form, SplitForm) && form.KeepID == linkKey.B && form.SplitID == linkKey.A)
                {
                    form.KeepID = keep;
                    form.SplitID = split;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"Split: could not count the locations on each side of link {linkKey.A}-{linkKey.B}: {ex.Message}");
            }
        }

        private static void OnSplitFormClosed(object sender, FormClosedEventArgs e) => SplitForm = null;

        protected async void ContextMenu_OnDelete(object sender, EventArgs e)
        {
            if (sender is ToolStripMenuItem menuItem)
            {
                if (menuItem.Tag is LocationLinkKey linkKey)
                {
                    await Store.LocationLinks.DeleteLink(linkKey.A, linkKey.B);
                }
            }
        }
        public ContextMenuStrip BuildMenuFor(object Obj, ContextMenuStrip menu)
        {
            if (menu is null)
                return null;

            // Any view of a link: a line, or a location's arrow marker for an overlapping location on an adjacent section
            if (Obj is IViewLocationLink link)
            {
                if (menu.Items.Count > 0)
                    menu.Items.Add(new ToolStripSeparator());

                ToolStripMenuItem menuDelete = new("Delete Link")
                {
                    Tag = link.Key
                };
                menuDelete.Click += ContextMenu_OnDelete;

                menu.Items.Add(menuDelete);

                menu.Items.Add(new ToolStripSeparator());

                ToolStripMenuItem menuSplit = new("Split structure")
                {
                    Tag = link.Key
                };
                menuSplit.Click += ContextMenu_OnSplit;
                menu.Items.Add(menuSplit);

                return menu;
            }

            return menu;
        }

        public ContextMenuStrip BuildMenuFor(Type ObjType, ContextMenuStrip Menu) => Menu;
    }
}
