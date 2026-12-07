using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using WebAnnotationModel;
using WebAnnotationModel.Objects;

namespace WebAnnotation.UI
{
    public partial class MergeStructuresForm : Form
    {
        /// <summary>
        /// Structure ID in the Keep box, or -1 when the box is empty or not a number. Setting a value of 0 or less empties the box.
        /// </summary>
        public long KeepID
        {
            get => StructureIdText.TryParse(textKeepID.Text, out long id) ? id : -1;
            set => textKeepID.Text = StructureIdText.ToText(value);
        }

        public MergeStructuresForm()
        {
            InitializeComponent();
        }

        /// <summary>
        /// Return true if the structures in the Keep and Merge text boxes have the same type
        /// </summary>
        /// <returns></returns>
        private async Task<(bool Valid, string Reason)> VerifyTypeMatchAsync()
        {
            if (!StructureIdText.TryParse(textKeepID.Text, out long KeepID) || !StructureIdText.TryParse(textMergeID.Text, out long MergeID))
            {
                return (false, "Could not parse ID number");
            }

            StructureObj mergeStruct = await Store.Structures.GetObjectByID(MergeID);
            StructureObj keepStruct = await Store.Structures.GetObjectByID(KeepID);

            if (keepStruct is null && mergeStruct is null)
                return (false, "Input IDs must be a valid structures");
            if (keepStruct is null)
                return (false, "No structure matches Keep ID");
            if (mergeStruct is null)
                return (false, "No structure matches Merge ID");
            if (keepStruct.TypeID != mergeStruct.TypeID)
                return (false, string.Format("Merged structures must have the same type. Merged {1} is not a {0}", keepStruct.Type.Name, mergeStruct.Type.Name));

            return (true, null);
        }

        private async void btnMerge_Click(object sender, EventArgs e)
        {
            if (!StructureIdText.TryParse(textKeepID.Text, out long KeepID) || !StructureIdText.TryParse(textMergeID.Text, out long MergeID))
            {
                return;
            }

            StructureObj keep = await Store.Structures.GetObjectByID(KeepID);
            StructureObj merge = await Store.Structures.GetObjectByID(MergeID);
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
                await Store.Structures.Merge(KeepID, MergeID);
            }
            catch (Exception except)
            {
                MessageBox.Show(except.Message, "Merge error", MessageBoxButtons.OK, MessageBoxIcon.Error);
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

        private async Task<(bool Valid, string Reason)> IsIDValidAsync(string Input)
        {
            //Check if the string is empty, that is OK
            if (Input.Length == 0)
                return (true, null);

            //If string is not empty it needs to be a number
            if (!StructureIdText.TryParse(Input, out long ID))
                return (false, null);

            StructureObj obj = await Store.Structures.GetObjectByID(ID);
            if (obj is null)
                return (false, "No structure found");

            return (true, obj.Label);
        }

        private async Task<(bool Valid, string Reason)> IsAllInputValidAsync()
        {
            if (!StructureIdText.TryParse(textKeepID.Text, out long KeepID) || !StructureIdText.TryParse(textMergeID.Text, out long SplitID))
            {
                return (false, "Input ID is not a number");
            }

            if (KeepID == SplitID)
                return (false, "Cannot merge structure to itself");

            return await VerifyTypeMatchAsync();
        }

        private async void textIDLabel_TextChanged(object sender, EventArgs e)
        {
            await UpdateUIForIDLabelTextChangedAsync();
        }

        private async void textKeepIDLabel_TextChanged(object sender, EventArgs e)
        {
            var (IDValid, Reason) = await IsIDValidAsync(textKeepID.Text);
            textKeepLabel.Text = Reason;
            await UpdateUIForIDLabelTextChangedAsync();
        }

        private async void textMergeIDLabel_TextChanged(object sender, EventArgs e)
        {
            var (IDValid, Reason) = await IsIDValidAsync(textMergeID.Text);
            textMergeLabel.Text = Reason;
            await UpdateUIForIDLabelTextChangedAsync();
        }

        private async Task UpdateUIForIDLabelTextChangedAsync()
        {
            var (valid, Reason) = await IsAllInputValidAsync();
            if (!valid)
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
