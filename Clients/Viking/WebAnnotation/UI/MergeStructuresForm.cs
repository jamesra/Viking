using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using WebAnnotationModel;

namespace WebAnnotation.UI
{
    public partial class MergeStructuresForm : Form
    {
        public MergeStructuresForm()
        {
            InitializeComponent();
        }

        /// <summary>
        /// Return true if the structures in the Keep and Merge text boxes have the same type
        /// </summary>
        /// <returns></returns>
        private bool VerifyTypeMatch(out string Reason)
        {
            Reason = null;

            if (!StructureIdText.TryParse(textKeepID.Text, out long KeepID) || !StructureIdText.TryParse(textMergeID.Text, out long MergeID))
            {
                Reason = "Could not parse ID number";
                return false;
            }

            StructureObj mergeStruct = Store.Structures.GetObjectByID(MergeID);
            StructureObj keepStruct = Store.Structures.GetObjectByID(KeepID);

            if (keepStruct is null && mergeStruct is null)
            {
                Reason = "Input IDs must be a valid structures";
                return false;
            }

            if (keepStruct is null)
            {
                Reason = "No structure matches Keep ID";
                return false;
            }

            if (mergeStruct is null)
            {
                Reason = "No structure matches Merge ID";
                return false;
            }

            if (keepStruct.TypeID != mergeStruct.TypeID)
            {
                Reason = string.Format("Merged structures must have the same type. Merged {1} is not a {0}", keepStruct.Type.Name, mergeStruct.Type.Name);
                return false;
            }

            return true;
        }

        private void btnMerge_Click(object sender, EventArgs e)
        {
            if (!StructureIdText.TryParse(textKeepID.Text, out long KeepID) || !StructureIdText.TryParse(textMergeID.Text, out long MergeID))
            {
                return;
            }

            StructureObj keep = Store.Structures.GetObjectByID(KeepID);
            StructureObj merge = Store.Structures.GetObjectByID(MergeID);
            if (keep is not null && merge is not null)
            {
                long[] shared = SharedLinkPartners(KeepID, MergeID,
                    keep.LinksCopy.Select(l => (l.SourceID, l.TargetID)),
                    merge.LinksCopy.Select(l => (l.SourceID, l.TargetID)));
                if (shared.Length > 0)
                {
                    MessageBox.Show(
                        $"Structures #{KeepID} and #{MergeID} are both linked to {string.Join(", ", shared.Select(id => "#" + id))}. " +
                        $"The server cannot merge them while #{MergeID} has its own copy of those links. " +
                        $"Delete #{MergeID}'s link to each of them, then merge again.",
                        "Merge Structures", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
            }

            try
            {
                Store.Structures.Merge(KeepID, MergeID);
            }
            catch (Exception except)
            {
                MessageBox.Show(
                    ServerErrorText.Format(
                        $"The server did not merge structure #{MergeID} into #{KeepID}.",
                        "Check both structure IDs and that you are connected, then try again. " +
                        "If the reason below is not clear, send it to the Viking developers.",
                        except),
                    "Merge error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            Close();
        }

        /// <summary>
        /// Partners that both structures link to in the same direction. MergeStructures re-points the merged structure's
        /// links to the kept one, and the unique (SourceID, TargetID) constraint on StructureLink then fails the whole
        /// merge with only a generic error (Docs RC, 2026-12-06: RC1 ribbons 40654 and 125090 of cell 595).
        /// </summary>
        internal static long[] SharedLinkPartners(long keepID, long mergeID,
            IEnumerable<(long Source, long Target)> keepLinks, IEnumerable<(long Source, long Target)> mergeLinks)
        {
            var keepSet = new HashSet<(long, long)>(keepLinks);
            return [.. mergeLinks
                .Select(l => l.Source == mergeID ? (Source: keepID, l.Target) : l.Target == mergeID ? (l.Source, Target: keepID) : l)
                .Where(moved => keepSet.Contains(moved) && moved.Source != moved.Target)
                .Select(moved => moved.Source == keepID ? moved.Target : moved.Source)
                .Distinct()
                .OrderBy(id => id)];
        }

        private void btnCancel_Click(object sender, EventArgs e) => Close();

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

            StructureObj obj = Store.Structures.GetObjectByID(ID, true);
            if (obj is null)
            {
                Reason = "No structure found";
                return false;
            }

            Reason = obj.Label;
            return true;
        }

        private bool IsAllInputValid(out string Reason)
        {
            Reason = null;

            if (!StructureIdText.TryParse(textKeepID.Text, out long KeepID) || !StructureIdText.TryParse(textMergeID.Text, out long SplitID))
            {
                Reason = "Input ID is not a number";
                return false;
            }

            if (KeepID == SplitID)
            {
                Reason = "Cannot merge structure to itself";
                return false;
            }

            return VerifyTypeMatch(out Reason);
        }

        private void textIDLabel_TextChanged(object sender, EventArgs e)
        {
            if (!IsAllInputValid(out string Reason))
            {
                textValidation.Text = Reason;
                btnMerge.Enabled = false;
            }
            else
            {
                textValidation.Text = null;
                btnMerge.Enabled = true;
            }
        }

        private void textKeepIDLabel_TextChanged(object sender, EventArgs e)
        {
            bool IDValid = IsIDValid(textKeepID.Text, out string Reason);
            textKeepLabel.Text = Reason;

            UpdateUIForIDLabelTextChanged();
        }

        private void textMergeIDLabel_TextChanged(object sender, EventArgs e)
        {
            bool IDValid = IsIDValid(textMergeID.Text, out string Reason);
            textMergeLabel.Text = Reason;

            UpdateUIForIDLabelTextChanged();
        }

        private void UpdateUIForIDLabelTextChanged()
        {
            if (!IsAllInputValid(out string Reason))
            {
                textValidation.Text = Reason;
                btnMerge.Enabled = false;
            }
            else
            {
                textValidation.Text = null;
                btnMerge.Enabled = true;
            }
        }
    }
}
