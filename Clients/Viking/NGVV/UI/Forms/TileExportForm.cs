using System;
using System.Windows.Forms;

namespace Viking.UI.Forms
{
    public partial class TileExportForm : Form
    {
        public String ExportPath;
        public Boolean ExportAll = true;
        public int FirstSectionInExport;
        public int LastSectionInExport;
        public int Downsample;

        public TileExportForm()
        {
            InitializeComponent();

            // The saved default is the text "%UserProfile%", which the export used as a folder name. Show the real path.
            textPath.Text = Environment.ExpandEnvironmentVariables(textPath.Text);
        }

        private void checkExportAll_CheckedChanged(object sender, EventArgs e)
        {
            groupRange.Enabled = !checkExportAll.Checked;
            ExportAll = checkExportAll.Checked;
        }

        private void btnOK_Click(object sender, EventArgs e)
        {
            ExportPath = Environment.ExpandEnvironmentVariables(textPath.Text);
            FirstSectionInExport = (int)numFirstSection.Value;
            LastSectionInExport = (int)numLastSection.Value;
            Downsample = (int)numDownsample.Value;
        }

        private void textPath_TextChanged(object sender, EventArgs e) => btnOK.Enabled = textPath.Text.Length > 0;

        private void numericUpDown1_ValueChanged(object sender, EventArgs e)
        {

        }

        private void btnBrowse_Click(object sender, EventArgs e)
        {
            using FolderBrowserDialog dlg = new();
            dlg.SelectedPath = textPath.Text;
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                textPath.Text = dlg.SelectedPath;
            }
        }
    }
}
