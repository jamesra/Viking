using System;
using System.Windows.Forms;
using Viking.Common;
using WebAnnotationModel;

namespace WebAnnotation.View
{
    internal class StructureLink_CanvasContextMenuView : IContextMenu
    {
        public StructureLinkKey linkKey;
        public StructureLinkObj modelObj;


        public long SourceID => modelObj.SourceID;

        public long TargetID => modelObj.TargetID;

        public bool Bidirectional => modelObj.Bidirectional;

        public StructureLink_CanvasContextMenuView(StructureLinkObj obj)
        {
            modelObj = obj;
            linkKey = obj.ID;
        }

        public StructureLink_CanvasContextMenuView(StructureLinkKey link)
        {
            linkKey = link;
            modelObj = Store.StructureLinks[link];
        }

        public static ContextMenuStrip ContextMenuGenerator(IViewStructureLink link)
        {
            StructureLink_CanvasContextMenuView contextMenuView = new(link.Key);
            return contextMenuView.ContextMenu;
        }

        public System.Windows.Forms.ContextMenuStrip ContextMenu
        {
            get
            {
                ContextMenuStrip menu = new();

                if (!modelObj.Bidirectional)
                {
                    ToolStripMenuItem menuFlip = new("Flip Direction");
                    menuFlip.Click += ContextMenu_OnFlip;
                    menu.Items.Add(menuFlip);
                }

                ToolStripMenuItem menuBidirectional = new("Bidirectional")
                {
                    Checked = modelObj.Bidirectional
                };
                menuBidirectional.Click += ContextMenu_OnBidirectional;
                menu.Items.Add(menuBidirectional);

                menu.Items.Add(new ToolStripSeparator());
                ToolStripMenuItem menuDelete = new("Delete");
                menuDelete.Click += ContextMenu_OnDelete;
                menu.Items.Add(menuDelete);

                return menu;
            }
        }

        protected void ContextMenu_OnFlip(object sender, EventArgs e) =>
            ReplaceLink(new StructureLinkObj(TargetID, SourceID, Bidirectional), "flipped");

        protected void ContextMenu_OnBidirectional(object sender, EventArgs e) =>
            ReplaceLink(new StructureLinkObj(SourceID, TargetID, !Bidirectional), Bidirectional ? "made one-way" : "made bidirectional");

        /// <summary>
        /// Changes the link by deleting it and creating <paramref name="newLink"/>: two server calls, not one change. When
        /// the second fails the link is gone, and the message says so and asks the user to draw it again (James's answer to
        /// review question q000902, 2026-12-06: fix the message only, no rollback).
        /// </summary>
        private void ReplaceLink(StructureLinkObj newLink, string change)
        {
            bool deleted = false;
            Store.StructureLinks.Remove(modelObj);
            try
            {
                Store.StructureLinks.Save();
                deleted = true;
                Store.StructureLinks.Create(newLink);
            }
            catch (Exception ex) when (ex is System.ServiceModel.CommunicationException || ex is TimeoutException)
            {
                string what = deleted
                    ? $"The link from structure {SourceID} to {TargetID} was deleted, but the server did not confirm the new link, so it was probably not created.\n\n" +
                      "Check whether the link is still shown. If it is not, draw it again."
                    : $"The server did not confirm the change, so the link from structure {SourceID} to {TargetID} was probably not {change}.\n\n" +
                      "Check your network connection, then try again.";
                MessageBox.Show(
                    what + "\n\nIf it fails again, press Ctrl+C to copy this message and send it to the Viking developers.\n\n" + $"Details:\n{ex}",
                    deleted ? "Link deleted, not re-created" : "Link not changed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        protected void ContextMenu_OnDelete(object sender, EventArgs e) => Delete();

        public void Delete()
        {
            Store.StructureLinks.Remove(modelObj);
            AnnotationOverlay.SaveStructureLinksWithMessageBoxOnError();
        }
    }
}
