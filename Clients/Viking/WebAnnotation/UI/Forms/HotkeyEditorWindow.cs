using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Xml.Linq;
using rogue1.codepharm.net.XSD.WebAnnotationUserSettings.xsd;
using Viking.AnnotationServiceTypes.Interfaces;
using WinFormsKeys = System.Windows.Forms.Keys;

namespace WebAnnotation.UI.Forms
{
    /// <summary>
    /// Annotation &gt; Edit Hotkeys (review q001983): rebind, turn off or add the volume's annotation hotkeys, and copy an
    /// action to change its tags or type (Ctrl+R without the Bipolar tag). Changes are saved per volume in
    /// <c>UserHotkeys.xml</c> (<see cref="UserHotkeys"/>) and used at once; the volume's own settings file is not changed.
    /// Built in code; the state and its checks live in <see cref="HotkeyEditorModel"/>.
    /// </summary>
    internal sealed class HotkeyEditorWindow : Window
    {
        private readonly Func<UserHotkeys, string?> save;
        private readonly HotkeyEditorModel model;
        private bool dirty;

        private readonly ListView list = new();
        private readonly TextBox keyBox = new() { IsReadOnly = true, Margin = new Thickness(0, 0, 0, 2) };
        private readonly ComboBox actionBox = new() { Margin = new Thickness(0, 0, 0, 8) };
        private readonly Button removeButton = new() { Margin = new Thickness(0, 0, 8, 0), MinWidth = 90 };
        private readonly Button restoreButton = new() { Content = "Restore volume default", MinWidth = 90 };
        private readonly StackPanel detailsPanel = new();
        private readonly TextBlock problemText = new() { TextWrapping = TextWrapping.Wrap, Foreground = System.Windows.Media.Brushes.DarkRed, Margin = new Thickness(0, 0, 0, 8) };
        private readonly TextBlock status = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
        private bool updatingEditor;

        /// <param name="volumeSettings">The volume's own settings file.</param>
        /// <param name="user">The user's saved changes.</param>
        /// <param name="reservedBy">What owns a chord before the hotkeys see it, else null.</param>
        /// <param name="actionProblem">Why an action cannot run from a hotkey, else null.</param>
        /// <param name="save">Saves and applies the changes; returns why they could not be used, else null.</param>
        internal HotkeyEditorWindow(XDocument volumeSettings, UserHotkeys user, Func<WinFormsKeys, string?> reservedBy,
            Func<XElement, string?> actionProblem, Func<UserHotkeys, string?> save)
        {
            this.save = save;
            model = new HotkeyEditorModel(volumeSettings, user, reservedBy, actionProblem);
            reserved = reservedBy;

            Title = "Edit Hotkeys";
            Width = 1100;
            Height = 640;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            DockPanel root = new() { Margin = new Thickness(12) };

            TextBlock intro = new()
            {
                Text = "Annotation hotkeys for this volume. Your changes are kept on this computer and used at once; the volume's own " +
                       "hotkeys file is not changed, and a newer one from the server still arrives for the keys you did not change.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8),
            };
            DockPanel.SetDock(intro, Dock.Top);
            root.Children.Add(intro);

            DockPanel bottom = new() { Margin = new Thickness(0, 8, 0, 0) };
            DockPanel.SetDock(bottom, Dock.Bottom);
            Button add = new() { Content = "_Add hotkey", MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
            add.Click += (_, _) => AddHotkey();
            Button restoreAll = new() { Content = "Restore _all to volume", MinWidth = 90 };
            restoreAll.Click += (_, _) => RestoreAll();
            Button saveButton = new() { Content = "_Save", MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
            saveButton.Click += (_, _) => Save();
            Button close = new() { Content = "_Close", MinWidth = 90 };
            close.Click += (_, _) => Close();
            StackPanel right = new() { Orientation = Orientation.Horizontal };
            right.Children.Add(saveButton);
            right.Children.Add(close);
            DockPanel.SetDock(right, Dock.Right);
            StackPanel leftButtons = new() { Orientation = Orientation.Horizontal };
            leftButtons.Children.Add(add);
            leftButtons.Children.Add(restoreAll);
            DockPanel.SetDock(leftButtons, Dock.Left);
            bottom.Children.Add(leftButtons);
            bottom.Children.Add(right);
            bottom.Children.Add(status);
            root.Children.Add(bottom);

            StackPanel editor = new() { Width = 360, Margin = new Thickness(12, 0, 0, 0) };
            DockPanel.SetDock(editor, Dock.Right);
            editor.Children.Add(new TextBlock { Text = "Key", FontWeight = FontWeights.Bold });
            editor.Children.Add(keyBox);
            editor.Children.Add(new TextBlock { Text = "Click the box and press the key combination.", FontSize = 11, Margin = new Thickness(0, 0, 0, 8) });
            keyBox.PreviewKeyDown += OnKeyBoxKeyDown;
            editor.Children.Add(new TextBlock { Text = "Action", FontWeight = FontWeights.Bold });
            editor.Children.Add(actionBox);
            actionBox.SelectionChanged += (_, _) => OnActionChosen();
            editor.Children.Add(problemText);
            StackPanel rowButtons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            removeButton.Click += (_, _) => RemoveSelected();
            restoreButton.Click += (_, _) => RestoreSelected();
            rowButtons.Children.Add(removeButton);
            rowButtons.Children.Add(restoreButton);
            editor.Children.Add(rowButtons);
            editor.Children.Add(new TextBlock { Text = "Action details", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 4) });
            editor.Children.Add(new ScrollViewer { Content = detailsPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 300 });
            root.Children.Add(editor);

            GridView columns = new();
            columns.Columns.Add(new GridViewColumn { Header = "Key", DisplayMemberBinding = new System.Windows.Data.Binding(nameof(RowItem.Key)), Width = 100 });
            columns.Columns.Add(new GridViewColumn { Header = "Action", DisplayMemberBinding = new System.Windows.Data.Binding(nameof(RowItem.Action)), Width = 310 });
            columns.Columns.Add(new GridViewColumn { Header = "Source", DisplayMemberBinding = new System.Windows.Data.Binding(nameof(RowItem.Source)), Width = 70 });
            columns.Columns.Add(new GridViewColumn { Header = "Note", DisplayMemberBinding = new System.Windows.Data.Binding(nameof(RowItem.Problem)), Width = 220 });
            list.View = columns;
            list.SelectionMode = SelectionMode.Single;
            list.SelectionChanged += (_, _) => ShowSelected();
            root.Children.Add(list);

            Content = root;
            Closing += OnClosing;
            Refresh(select: 0);
        }

        private readonly Func<WinFormsKeys, string?> reserved;

        /// <summary>One line of the list.</summary>
        private sealed class RowItem
        {
            internal RowItem(HotkeyEditorRow row, string? problem)
            {
                Row = row;
                Key = string.IsNullOrWhiteSpace(row.Chord.KeyName) ? "(no key)" : row.Chord.ToString();
                Action = row.Action;
                Source = row.Source;
                Problem = problem ?? "";
            }

            internal HotkeyEditorRow Row { get; }
            public string Key { get; }
            public string Action { get; }
            public string Source { get; }
            public string Problem { get; }
        }

        private HotkeyEditorRow? Selected => (list.SelectedItem as RowItem)?.Row;

        private void Refresh(int? select = null, HotkeyEditorRow? selectRow = null)
        {
            int index = select ?? list.SelectedIndex;
            List<RowItem> items = model.Rows.Select(r => new RowItem(r, model.ProblemOf(r))).ToList();
            list.ItemsSource = items;
            if (selectRow is not null)
                index = items.FindIndex(i => ReferenceEquals(i.Row, selectRow));
            if (items.Count > 0)
                list.SelectedIndex = Math.Max(0, Math.Min(index, items.Count - 1));
            list.ScrollIntoView(list.SelectedItem);
            ShowSelected();
        }

        private void Changed(HotkeyEditorRow? row)
        {
            dirty = true;
            status.Text = "Not saved";
            Refresh(selectRow: row);
        }

        private void ShowSelected()
        {
            HotkeyEditorRow? row = Selected;
            updatingEditor = true;
            try
            {
                keyBox.Text = row is null ? "" : string.IsNullOrWhiteSpace(row.Chord.KeyName) ? "(press a key)" : row.Chord.ToString();
                actionBox.ItemsSource = model.ActionNames.ToList();
                actionBox.SelectedItem = row?.Action;
                problemText.Text = row is null ? "" : model.ProblemOf(row) ?? "";
                removeButton.Content = row is { FromVolume: false } ? "_Delete" : "_Turn off";
                removeButton.IsEnabled = row is not null && !row.Off;
                restoreButton.IsEnabled = row is { FromVolume: true } && row.IsChanged;
                keyBox.IsEnabled = actionBox.IsEnabled = row is not null && !row.Off;
            }
            finally
            {
                updatingEditor = false;
            }

            ShowActionDetails(row?.Action);
        }

        /// <summary>The selected row's action: editable for a user action, read-only with a Copy button for a volume one.</summary>
        private void ShowActionDetails(string? name)
        {
            detailsPanel.Children.Clear();
            XElement? action = name is null ? null : model.FindAction(name);
            if (action is null)
                return;

            bool mine = model.IsUserAction(name!);
            detailsPanel.Children.Add(new TextBlock { Text = KindOf(action) + (mine ? " (yours)" : " (from the volume)"), Margin = new Thickness(0, 0, 0, 4) });

            foreach (string attribute in EditableAttributes(action))
            {
                detailsPanel.Children.Add(new TextBlock { Text = attribute, FontSize = 11 });
                TextBox box = new() { Text = (string?)action.Attribute(attribute) ?? "", IsReadOnly = !mine, Margin = new Thickness(0, 0, 0, 4) };
                if (attribute == "Tags" || attribute == "Values")
                    box.ToolTip = "Separate several with ';'";
                if (mine)
                {
                    string attributeName = attribute;
                    box.LostFocus += (_, _) => SetAttribute(name!, attributeName, box.Text);
                }
                detailsPanel.Children.Add(box);
            }

            StackPanel buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            Button copy = new() { Content = "Co_py as my action", MinWidth = 90, Margin = new Thickness(0, 0, 8, 0), ToolTip = "Copy this action so you can change its tags or type, and use the copy for this hotkey." };
            copy.Click += (_, _) => CopySelectedAction();
            buttons.Children.Add(copy);
            if (mine)
            {
                Button delete = new() { Content = "Delete my action", MinWidth = 90 };
                delete.Click += (_, _) =>
                {
                    model.DeleteUserAction(name!);
                    Changed(Selected);
                };
                buttons.Children.Add(delete);
            }
            detailsPanel.Children.Add(buttons);
        }

        /// <summary>The attributes shown for an action: those its element type defines, Name first.</summary>
        internal static IEnumerable<string> EditableAttributes(XElement action) => action.Name.LocalName switch
        {
            "CreateStructureCommandAction" => ["Name", "TypeID", "AnnotationType", "Tags"],
            "ToggleStructureTagCommandAction" => ["Name", "Tag", "Value", "Values", "SetValueToUsername"],
            "ToggleLocationTagCommandAction" => ["Name", "Tag", "Value", "Values"],
            "ChangeLocationAnnotationTypeAction" => ["Name", "AnnotationType"],
            _ => ["Name"],
        };

        private static string KindOf(XElement action) => action.Name.LocalName switch
        {
            "CreateStructureCommandAction" => "Annotate: starts a new structure",
            "ToggleStructureTagCommandAction" => "Structure tag",
            "ToggleLocationTagCommandAction" or "ToggleLocationTerminalCommandAction" => "Location tag",
            "ChangeLocationAnnotationTypeAction" => "Convert annotation",
            _ => "Command",
        };

        private void SetAttribute(string actionName, string attribute, string value)
        {
            XElement? action = model.FindAction(actionName);
            if (action is null || ((string?)action.Attribute(attribute) ?? "") == value.Trim())
                return;
            if (!model.SetUserActionAttribute(actionName, attribute, value))
            {
                status.Text = attribute == "Name" ? $"\"{value.Trim()}\" is blank or already used." : $"{attribute} was not changed.";
                ShowSelected();
                return;
            }
            Changed(Selected);
        }

        private void CopySelectedAction()
        {
            HotkeyEditorRow? row = Selected;
            if (row is null)
                return;
            string? copy = model.CopyAction(row.Action);
            if (copy is null)
                return;
            row.Action = copy;
            Changed(row);
        }

        private void OnKeyBoxKeyDown(object sender, KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            // Tab moves on, as in any box; the other keys are captured.
            if (key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None)
                return;

            e.Handled = true;
            WinFormsKeys keyData = (WinFormsKeys)KeyInterop.VirtualKeyFromKey(key);
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) keyData |= WinFormsKeys.Control;
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) keyData |= WinFormsKeys.Shift;
            if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) keyData |= WinFormsKeys.Alt;

            HotkeyChord? chord = HotkeyChord.FromKeyData(keyData);
            HotkeyEditorRow? row = Selected;
            if (chord is null || row is null || chord.SameAs(row.Chord))
                return;

            if (reserved(chord.KeyData) is { } owner)
            {
                status.Text = $"{chord} is used by {owner}, so a hotkey on it would never fire.";
                return;
            }

            HotkeyEditorRow? other = model.Rows.FirstOrDefault(r => !ReferenceEquals(r, row) && !r.Off && r.Chord.SameAs(chord));
            if (other is not null)
            {
                MessageBoxResult answer = MessageBox.Show(this, $"{chord} already runs \"{other.Action}\". Use it for \"{row.Action}\" instead?",
                    "Edit Hotkeys", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (answer != MessageBoxResult.Yes)
                    return;
                model.Remove(other);
            }

            row.Chord = chord;
            Changed(row);
        }

        private void OnActionChosen()
        {
            if (updatingEditor || Selected is not { } row || actionBox.SelectedItem is not string action || action == row.Action)
                return;
            row.Action = action;
            Changed(row);
        }

        private void AddHotkey()
        {
            HotkeyEditorRow row = model.AddRow(new HotkeyChord("", false, false, false), model.ActionNames.FirstOrDefault() ?? "");
            Changed(row);
            keyBox.Focus();
        }

        private void RemoveSelected()
        {
            if (Selected is not { } row)
                return;
            model.Remove(row);
            Changed(row.FromVolume ? row : null);
        }

        private void RestoreSelected()
        {
            if (Selected is not { } row)
                return;
            row.Restore();
            Changed(row);
        }

        private void RestoreAll()
        {
            if (MessageBox.Show(this, "Put every hotkey back to the volume's and delete your actions?", "Edit Hotkeys",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            model.RestoreAll();
            Changed(null);
        }

        /// <summary>Saves and applies; keeps the window's state when the changes cannot be used.</summary>
        private bool Save()
        {
            HotkeyEditorRow? unbound = model.Rows.FirstOrDefault(r => !r.Off && string.IsNullOrWhiteSpace(r.Chord.KeyName));
            if (unbound is not null)
            {
                status.Text = $"Choose a key for \"{unbound.Action}\" or delete that row.";
                Refresh(selectRow: unbound);
                return false;
            }

            string? error = save(model.ToUserHotkeys());
            if (error is not null)
            {
                MessageBox.Show(this, "Your hotkeys were not saved: " + error, "Edit Hotkeys", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            dirty = false;
            status.Text = "Saved. The new hotkeys work now.";
            return true;
        }

        private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!dirty)
                return;
            MessageBoxResult answer = MessageBox.Show(this, "Save your hotkey changes?", "Edit Hotkeys", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel || (answer == MessageBoxResult.Yes && !Save()))
                e.Cancel = true;
        }

        /// <summary>
        /// Opens the editor for the open volume, wired to <see cref="Global"/>: the volume's file, the user's changes, the
        /// overlay's and viewer's reserved keys, and the shapes a hotkey can place.
        /// </summary>
        internal static void Open()
        {
            XDocument? volume = Global.LoadVolumeUserSettingsDocument();
            if (volume is null)
            {
                System.Windows.Forms.MessageBox.Show("This volume's hotkeys have not been downloaded yet. Try again in a moment.", "Edit Hotkeys");
                return;
            }

            HotkeyEditorWindow window = new(volume, UserHotkeys.Load(Global.UserHotkeysFilePath),
                keys => AnnotationOverlay.UnavailableBecause(keys, AnnotationOverlay.CurrentOverlay?.Parent?.KeyTable),
                ActionProblem,
                changes =>
                {
                    string? error = UserHotkeys.CheckMerged(volume, changes);
                    if (error is null)
                        Global.SaveUserHotkeys(changes);
                    return error;
                });
            Viking.UI.WPF.Forms.ModelessWindow.ShowFromWinForms(window);
        }

        /// <summary>Why a hotkey cannot run <paramref name="action"/>: an unknown structure type number or a shape it cannot place.</summary>
        internal static string? ActionProblem(XElement action)
        {
            if (action.Name.LocalName != "CreateStructureCommandAction")
                return null;
            if (!long.TryParse((string?)action.Attribute("TypeID"), out _))
                return "TypeID must be a structure type number";
            string? shape = (string?)action.Attribute("AnnotationType");
            if (string.IsNullOrWhiteSpace(shape))
                return null;
            if (!AnnotationExtensions.TryGetLocationType(shape!, out LocationType type) || !AnnotationOverlay.HotkeyPlaceableTypes.Contains(type))
                return $"A hotkey cannot place AnnotationType \"{shape}\"; use Circle, OpenCurve, ClosedCurve or CurvePolygon";
            return null;
        }
    }
}
