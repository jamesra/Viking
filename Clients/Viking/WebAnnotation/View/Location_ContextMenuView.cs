using System;
using System.Windows.Forms;
using WebAnnotation.ViewModel;

namespace WebAnnotation.View
{
    internal class Location_CanvasContextMenuView(long LocationID) : Location_ViewModelBase(LocationID)
    {
        public static ContextMenuStrip ContextMenuGenerator(IViewLocation loc)
        {
            Location_CanvasContextMenuView? contextMenuView = null;
            try
            {
                contextMenuView = new Location_CanvasContextMenuView(loc.ID);
            }
            catch (ArgumentException)
            {
                ContextMenuStrip menu = new();
                menu.Items.Add($"Unable to load location {loc.ID}");
                return menu;
            }

            return contextMenuView.ContextMenu;
        }

        public override ContextMenuStrip ContextMenu
        {
            get
            {
                ContextMenuStrip menu = base.ContextMenu;

                // First, so a proposed segmentation can be accepted from the annotation without finding the thin ring.
                AnnotationOverlay.CurrentOverlay?.AddAcceptSegmentationMenu(menu, ID);

                return menu;
            }
        }
    }
}
