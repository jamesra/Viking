using Hamr.Core;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace Hamr
{
    /// <summary>
    /// Lists the structures whose label fits what was typed, and asks which of them to mesh: a short label can fit
    /// hundreds of cells, and each takes a while.
    /// </summary>
    internal sealed class StructurePicker : Window
    {
        readonly ListView _list = new() { SelectionMode = SelectionMode.Extended };

        /// <summary>The chosen structures, in the order listed.</summary>
        public List<LabelledStructure> Chosen => [.. _list.Items.Cast<LabelledStructure>().Where(_list.SelectedItems.Contains)];

        public StructurePicker(Window owner, IReadOnlyList<LabelledStructure> matches, string searched)
        {
            Owner = owner;
            Title = $"{Program.AppTitle}: choose structures";
            Width = 480;
            Height = 560;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            GridView columns = new();
            columns.Columns.Add(new GridViewColumn { Header = "ID", Width = 90, DisplayMemberBinding = new Binding(nameof(LabelledStructure.ID)) });
            columns.Columns.Add(new GridViewColumn { Header = "Label", Width = 200, DisplayMemberBinding = new Binding(nameof(LabelledStructure.Label)) });
            columns.Columns.Add(new GridViewColumn { Header = "Type", Width = 110, DisplayMemberBinding = new Binding(nameof(LabelledStructure.Type)) });
            _list.View = columns;
            _list.ItemsSource = matches;

            TextBlock heading = new()
            {
                Text = $"{matches.Count} structures match {searched}. Choose one or more (Ctrl or Shift adds to the choice).",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            };

            Button all = new() { Content = "Select _all", Padding = new Thickness(10, 2, 10, 2) };
            all.Click += (_, _) => { _list.SelectAll(); _list.Focus(); };
            Button mesh = new() { Content = "_Mesh", IsDefault = true, IsEnabled = false, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(8, 0, 0, 0) };
            mesh.Click += (_, _) => DialogResult = true;
            Button cancel = new() { Content = "Cancel", IsCancel = true, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(8, 0, 0, 0) };
            _list.SelectionChanged += (_, _) =>
            {
                int count = _list.SelectedItems.Count;
                mesh.IsEnabled = count > 0;
                mesh.Content = count > 1 ? $"_Mesh {count} structures" : "_Mesh";
            };
            _list.MouseDoubleClick += (_, e) =>
            {
                if (ItemsControl.ContainerFromElement(_list, (DependencyObject)e.OriginalSource) is ListViewItem)
                    DialogResult = true;
            };

            StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            buttons.Children.Add(all);
            buttons.Children.Add(mesh);
            buttons.Children.Add(cancel);

            DockPanel root = new() { Margin = new Thickness(12) };
            DockPanel.SetDock(heading, Dock.Top);
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(heading);
            root.Children.Add(buttons);
            root.Children.Add(_list);
            Content = root;
            Loaded += (_, _) => _list.Focus();
        }
    }
}
