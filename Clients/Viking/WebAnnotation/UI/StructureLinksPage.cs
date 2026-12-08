#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Viking.Common;
using WebAnnotation.ViewModel;
using WebAnnotationModel;

namespace WebAnnotation.UI
{
    /// <summary>
    /// The Links tab of a structure's properties: every structure link of the structure, whatever sections its two ends
    /// are on, with Delete. A link is otherwise drawn, and deleted, only on a section where both structures have a
    /// location, so a link whose ends share no section could not be removed in Viking (review q001065, James, 2026-12-07).
    /// Delete goes through the same store call and server rights check as the link line's Delete.
    /// </summary>
    [PropertyPage(typeof(Structure), 4)]
    public class StructureLinksPage : Viking.UI.BaseClasses.PropertyPageBase
    {
        /// <summary>One row: the link and the structure at its other end.</summary>
        internal readonly record struct LinkRow(StructureLinkObj Link, long OtherID, string Direction);

        private readonly ListView listLinks;
        private readonly Button buttonDelete;
        private readonly Label labelStatus;
        private Structure? Obj;

        public StructureLinksPage()
        {
            Title = "Links";

            listLinks = new ListView
            {
                Dock = DockStyle.Fill,
                View = System.Windows.Forms.View.Details,
                FullRowSelect = true,
                HideSelection = false,
                MultiSelect = true,
            };
            listLinks.Columns.Add("Direction", 90);
            listLinks.Columns.Add("Structure", 220);
            listLinks.Columns.Add("ID", 80);
            listLinks.SelectedIndexChanged += (_, _) => buttonDelete!.Enabled = listLinks.SelectedItems.Count > 0;

            buttonDelete = new Button { Text = "Delete", Enabled = false, AutoSize = true, Anchor = AnchorStyles.Right };
            buttonDelete.Click += (_, _) => DeleteSelected();

            labelStatus = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 3) };

            TableLayoutPanel bottom = new() { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 2 };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bottom.Controls.Add(labelStatus, 0, 0);
            bottom.Controls.Add(buttonDelete, 1, 0);

            Controls.Add(listLinks);
            Controls.Add(bottom);
        }

        /// <summary>The rows for <paramref name="structureId"/>'s links, sorted by the other structure's ID.</summary>
        internal static List<LinkRow> Rows(long structureId, IEnumerable<StructureLinkObj> links) =>
        [
            .. links
                .Select(link =>
                {
                    bool outgoing = link.SourceID == structureId;
                    long other = outgoing ? link.TargetID : link.SourceID;
                    string direction = link.Bidirectional ? "Both ways" : outgoing ? "To" : "From";
                    return new LinkRow(link, other, direction);
                })
                .OrderBy(row => row.OtherID)
        ];

        protected override void OnShowObject(object Object)
        {
            Obj = Object as Structure;
            Debug.Assert(Obj != null);
            _ = FillAsync();
        }

        /// <summary>Lists the links at once with the cached names, then fills in names fetched from the server.</summary>
        private async Task FillAsync()
        {
            if (Obj is null)
                return;

            List<LinkRow> rows = Rows(Obj.ID, Obj.modelObj.LinksCopy);
            listLinks.BeginUpdate();
            listLinks.Items.Clear();
            foreach (LinkRow row in rows)
            {
                ListViewItem item = new([row.Direction, StructureName(row.OtherID, fetch: false), row.OtherID.ToString()]) { Tag = row };
                listLinks.Items.Add(item);
            }

            listLinks.EndUpdate();
            labelStatus.Text = rows.Count switch { 0 => "No links", 1 => "1 link", _ => $"{rows.Count} links" };
            buttonDelete.Enabled = false;

            long[] ids = [.. rows.Select(row => row.OtherID).Distinct()];
            Dictionary<long, string> names = await Task.Run(() => ids.ToDictionary(id => id, id => StructureName(id, fetch: true)));
            if (IsDisposed)
                return;

            foreach (ListViewItem item in listLinks.Items)
            {
                if (item.Tag is LinkRow row && names.TryGetValue(row.OtherID, out string? name))
                    item.SubItems[1].Text = name;
            }
        }

        /// <summary>"Cell 12 (label)", or "Structure 12" when the structure is not known.</summary>
        private static string StructureName(long id, bool fetch)
        {
            StructureObj? structure = null;
            try
            {
                structure = Store.Structures.GetObjectByID(id, fetch);
            }
            catch (Exception e) when (e is System.ServiceModel.CommunicationException or TimeoutException)
            {
                Trace.WriteLine($"Structure {id} name not loaded: {e.Message}", "WebAnnotation");
            }

            return StructureDeletePrompt.Name(structure?.Type?.Name, id, structure?.Label);
        }

        private void DeleteSelected()
        {
            List<LinkRow> selected = [.. listLinks.SelectedItems.Cast<ListViewItem>().Select(item => item.Tag).OfType<LinkRow>()];
            if (selected.Count == 0)
                return;

            string what = selected.Count == 1
                ? $"the link {selected[0].Direction.ToLowerInvariant()} {listLinks.SelectedItems[0].SubItems[1].Text}"
                : $"{selected.Count} links";
            if (MessageBox.Show(this, $"Delete {what}?", "Delete links", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            foreach (LinkRow row in selected)
                Store.StructureLinks.Remove(row.Link);

            AnnotationOverlay.SaveStructureLinksWithMessageBoxOnError();
            _ = FillAsync();
        }
    }
}
