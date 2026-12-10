using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Forms;
using WebAnnotationModel;

namespace WebAnnotation.UI
{
    public partial class SplitStructuresForm : Form
    {
        /// <summary>
        /// Location ID in the Keep box, or -1 when the box is empty or not a number. Setting a value of 0 or less empties the box.
        /// </summary>
        public long KeepID
        {
            get => StructureIdText.TryParse(textKeepID.Text, out long id) ? id : -1;
            set => textKeepID.Text = StructureIdText.ToText(value);
        }

        /// <summary>
        /// Location ID in the Split box, or -1 when the box is empty or not a number. Setting a value of 0 or less empties the box.
        /// </summary>
        public long SplitID
        {
            get => StructureIdText.TryParse(textSplitID.Text, out long id) ? id : -1;
            set => textSplitID.Text = StructureIdText.ToText(value);
        }

        public SplitStructuresForm()
        {
            InitializeComponent();
        }

        private bool IsIDValid(string Input, out string Reason)
        {
            Reason = null;

            //Check if the string is empty, that is OK
            if (Input.Length == 0)
            {
                return true;
            }

            //If string is not empty it needs to be a number
            if (!StructureIdText.TryParse(Input, out long ID))
            {
                return false;
            }

            LocationObj obj = Store.Locations.GetObjectByID(ID);
            if (obj is null)
            {
                Reason = "No Location found";
                return false;
            }

            Reason = obj.Parent.Label;
            return true;
        }

        private bool IsAllInputValid(out string Reason)
        {
            Reason = null;

            if (!StructureIdText.TryParse(textKeepID.Text, out long KeepID) || !StructureIdText.TryParse(textSplitID.Text, out long SplitID))
            {
                Reason = "Input ID is not a number";
                return false;
            }

            if (KeepID == SplitID)
            {
                Reason = "Location ID's must not be equal";
                return false;
            }

            return VerifyStructureMatch(out Reason);
        }

        /// <summary>
        /// Return true if the structures in the Keep and Split are from the same structure
        /// </summary>
        /// <returns></returns>
        private bool VerifyStructureMatch(out string Reason)
        {
            Reason = null;

            if (!StructureIdText.TryParse(textKeepID.Text, out long KeepID) || !StructureIdText.TryParse(textSplitID.Text, out long SplitID))
            {
                Reason = "Input ID must be a number";
                return false;
            }

            LocationObj keepLoc = Store.Locations.GetObjectByID(KeepID);
            LocationObj splitLoc = Store.Locations.GetObjectByID(SplitID);

            if (keepLoc is null && splitLoc is null)
            {
                Reason = "Input IDs must be a valid location";
                return false;
            }

            if (keepLoc is null)
            {
                Reason = "Keep Location ID must be a valid location";
                return false;
            }

            if (splitLoc is null)
            {
                Reason = "Split Location ID must be a valid location";
                return false;
            }

            if (keepLoc.ParentID != splitLoc.ParentID)
            {
                Reason =
                    $"Location IDs must be from the same structure. Structure {keepLoc.ParentID} not equal to {splitLoc.ParentID}";
                return false;
            }

            return true;
        }

        private void textKeepID_TextChanged(object sender, EventArgs e)
        {
            bool IDValid = IsIDValid(textKeepID.Text, out string Reason);
            textKeepLabel.Text = Reason;

            UpdateUIForIDLabelTextChanged();
        }

        private void textSplitID_TextChanged(object sender, EventArgs e)
        {
            bool IDValid = IsIDValid(textSplitID.Text, out string Reason);
            textSplitLabel.Text = Reason;

            UpdateUIForIDLabelTextChanged();
        }

        private void UpdateUIForIDLabelTextChanged()
        {
            if (!IsAllInputValid(out string Reason))
            {
                textInfo.Text = Reason;
                btnSplit.Enabled = false;
            }
            else
            {
                textInfo.Text = null;
                btnSplit.Enabled = true;
            }
        }

        private void btnSplit_Click(object sender, EventArgs e)
        {
            if (!StructureIdText.TryParse(textKeepID.Text, out long KeepLocID) || !StructureIdText.TryParse(textSplitID.Text, out long MergeLocID))
            {
                return;
            }

            // Another chain still joins the two ends: the server's split would move both sides, so only the chosen link is
            // deleted, through the store so views update, and the structure is left as it is (James, 2026-12-07).
            if (FindOtherPath(KeepLocID, MergeLocID, out IReadOnlyDictionary<long, int> sections) is { } path)
            {
                if (Store.LocationLinks.DeleteLink(KeepLocID, MergeLocID))
                {
                    MessageBox.Show(SplitSides.LinkRemovedMessage(KeepLocID, MergeLocID, path, sections),
                        "Link removed, structure not split", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    Close();
                }
                else
                {
                    MessageBox.Show(SplitSides.LinkNotRemovedMessage(KeepLocID, MergeLocID, path, sections),
                        "Split error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }

                return;
            }

            try
            {
                Store.Structures.SplitAtLocationLink(KeepLocID, MergeLocID);

            }
            catch (Exception except)
            {
                if (SplitSides.ServerRefusalMessage(KeepLocID, MergeLocID, except) is string refused)
                {
                    MessageBox.Show(refused, "Structure not split", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                MessageBox.Show(
                    ServerErrorText.Format(
                        $"The server did not split the structure at the link between locations #{KeepLocID} and #{MergeLocID}.",
                        "Check that the two locations are linked to each other and that you are connected, then try again. " +
                        "If the reason below is not clear, send it to the Viking developers.",
                        except),
                    "Split error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            Close();
        }

        /// <summary>
        /// The other chain of links between the two locations, read from the server, or null when the link is the only one.
        /// The server's split follows links from the split end, so with a second path it would move the kept end as well.
        /// <paramref name="sections"/> gets the section of every location of the structure, for the message.
        /// When the locations cannot be read the split goes ahead as before (the server call would report the error).
        /// </summary>
        private static IReadOnlyList<long>? FindOtherPath(long keepLocID, long splitLocID, out IReadOnlyDictionary<long, int> sections)
        {
            Dictionary<long, int> sectionOf = [];
            sections = sectionOf;

            long? structureID = Store.Locations.GetObjectByID(keepLocID)?.ParentID;
            if (!structureID.HasValue)
                return null;

            Cursor old = Cursor.Current;
            Cursor.Current = Cursors.WaitCursor;
            try
            {
                Dictionary<long, IEnumerable<long>> graph = [];
                foreach (LocationObj loc in Store.Locations.GetLocationsForStructure(structureID.Value))
                {
                    graph[loc.ID] = [.. loc.Links];
                    sectionOf[loc.ID] = loc.Section;
                }
                return SplitSides.OtherPath(keepLocID, splitLocID, graph);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"Split: could not read the links of structure {structureID}: {ex.Message}");
                return null;
            }
            finally
            {
                Cursor.Current = old;
            }
        }

        private void btnCancel_Click(object sender, EventArgs e) => Close();

        private void textKeepID_Validating(object sender, CancelEventArgs e)
        {
            e.Cancel = true;

            if (!IsIDValid(textKeepID.Text, out string Reason))
            {
                textKeepLabel.Text = Reason;
                return;
            }

            textKeepLabel.Text = "";
            e.Cancel = false;

            ValidateSplitButton();
        }

        private void textSplitID_Validating(object sender, CancelEventArgs e)
        {
            e.Cancel = true;

            if (!IsIDValid(textSplitID.Text, out string Reason))
            {
                textSplitLabel.Text = Reason;
                return;
            }

            textSplitLabel.Text = "";
            e.Cancel = false;

            ValidateSplitButton();
        }

        private void ValidateSplitButton()
        {
            if (!IsAllInputValid(out string reason))
            {
                textInfo.Text = reason;
                btnSplit.Enabled = false;
            }
            else
            {
                btnSplit.Enabled = true;
                textInfo.Text = null;
            }
        }

        private void btnFlip_Click(object sender, EventArgs e) => (SplitID, KeepID) = (KeepID, SplitID);
    }
}
