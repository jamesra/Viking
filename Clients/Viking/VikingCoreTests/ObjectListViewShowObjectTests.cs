using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Windows.Forms;
using Viking.UI.BaseClasses;

namespace VikingCoreTests
{
    /// <summary>
    /// The Sections list follows the viewed section with <see cref="ObjectListView.ShowObject"/>. That is not a selection by
    /// the user, so it must not raise SelectedIndexChanged, whose handler ends the viewer's current command.
    /// </summary>
    [TestClass]
    public class ObjectListViewShowObjectTests
    {
        [STATestMethod]
        public void ShowObjectSelectsTheRowWithoutRaisingTheSelectionEvent()
        {
            using Form form = new() { ShowInTaskbar = false };
            using ObjectListView list = new() { Dock = DockStyle.Fill };
            form.Controls.Add(list);
            list.Columns.Add("Name");
            foreach (string name in new[] { "a", "b", "c" })
                list.Items.Add(new ListViewItem(name) { Tag = name });
            _ = form.Handle;
            _ = list.Handle;
            Assert.IsTrue(list.IsHandleCreated);
            list.Items[0].Selected = true;

            List<int> raised = [];
            list.SelectedIndexChanged += (_, _) => raised.Add(list.SelectedIndices.Count);

            list.ShowObject("c");

            Assert.AreEqual(1, list.SelectedIndices.Count);
            Assert.AreEqual(2, list.SelectedIndices[0]);
            Assert.AreEqual(0, raised.Count);

            list.Items[1].Selected = true;
            Assert.AreNotEqual(0, raised.Count, "a selection made any other way still raises the event");
        }
    }
}
