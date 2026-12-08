using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using WebAnnotation.UI;
using WebAnnotationModel;
using WebAnnotationModel.Objects;

namespace WebAnnotation.ViewModel
{
    /// <summary>
    /// The location menu's "Links" submenu: one row per linked location, "section: location ID", sorted by section and then
    /// ID, each with Go to and Delete Link (review q001265, James, 2026-12-08). Viking draws a link only when both ends are
    /// loaded, so a link to a far-away section is never drawn; this is where it can be found and removed.
    /// </summary>
    internal static class LocationLinksMenu
    {
        public const string Header = "Links (section: location)";

        /// <summary>
        /// Adds the submenu for <paramref name="location"/> when it has links. The partners are read when the submenu opens,
        /// so opening the right-click menu never waits for the server.
        /// </summary>
        public static void Add(ContextMenuStrip menu, LocationObj location)
        {
            if (location.LinksCopy.Length == 0)
                return;

            ToolStripMenuItem links = new(Header);
            links.DropDownItems.Add("(loading)"); // gives the item its arrow until it opens
            links.DropDownOpening += async (_, _) => await Populate(links, location);
            menu.Items.Add(links);
        }

        private static async Task Populate(ToolStripMenuItem links, LocationObj location)
        {
            long[] partnerIDs = location.LinksCopy;
            Dictionary<long, LocationObj> partners = [];
            try
            {
                GetByIDResult<long, LocationObj> fetched = await Store.Locations.GetObjectsByIDs(partnerIDs);
                foreach (LocationObj p in fetched.Found.Where(p => p is not null))
                    partners[p.ID] = p;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"Links menu: could not read the partners of location {location.ID}: {ex.Message}");
            }

            links.DropDownItems.Clear();

            foreach (Row row in Rows(partnerIDs.Select(id => (id, partners.TryGetValue(id, out LocationObj? p) ? (long?)Math.Round(p.Z) : null))))
            {
                ToolStripMenuItem item = new(row.Label);
                ToolStripMenuItem goTo = new("Go to");
                goTo.Click += async (_, _) => await AnnotationOverlay.GoToLocation(row.LocationID);
                goTo.Enabled = row.Section.HasValue;
                ToolStripMenuItem delete = new("Delete Link");
                delete.Click += async (_, _) => await DeleteLink(location.ID, row.LocationID);
                item.DropDownItems.Add(goTo);
                item.DropDownItems.Add(delete);
                links.DropDownItems.Add(item);
            }
        }

        private static async Task DeleteLink(long locationID, long partnerID)
        {
            if (await Store.LocationLinks.DeleteLink(locationID, partnerID))
                return;

            MessageBox.Show($"The link between locations {locationID} and {partnerID} was not deleted. Check your network connection and that you may edit this structure, then try again.",
                "Link not deleted", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        /// <summary>One row of the submenu.</summary>
        internal readonly record struct Row(long LocationID, long? Section, string Label);

        /// <summary>
        /// The rows for partners given as (location ID, section or null when the location could not be read): sorted by
        /// section, then ID; unreadable partners last, labelled "?".
        /// </summary>
        internal static IReadOnlyList<Row> Rows(IEnumerable<(long LocationID, long? Section)> partners) =>
            [.. partners
                .Distinct()
                .OrderBy(p => p.Section.HasValue ? 0 : 1)
                .ThenBy(p => p.Section ?? 0)
                .ThenBy(p => p.LocationID)
                .Select(p => new Row(p.LocationID, p.Section, $"{(p.Section.HasValue ? p.Section.Value.ToString() : "?")}: {p.LocationID}"))];
    }
}
