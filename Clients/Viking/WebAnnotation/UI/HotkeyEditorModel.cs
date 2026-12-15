using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using System.Xml.Linq;

namespace WebAnnotation.UI
{
    /// <summary>One hotkey in the editor: a volume binding (possibly changed or turned off) or one the user added.</summary>
    internal sealed class HotkeyEditorRow
    {
        internal HotkeyEditorRow(HotkeyChord chord, string action, bool fromVolume)
        {
            Chord = chord;
            Action = action;
            if (fromVolume)
            {
                VolumeChord = chord;
                VolumeAction = action;
            }
        }

        internal HotkeyChord Chord { get; set; }
        internal string Action { get; set; }

        /// <summary>True for a volume binding the user turned off.</summary>
        internal bool Off { get; set; }

        /// <summary>The volume binding this row started as; null for a row the user added.</summary>
        internal HotkeyChord? VolumeChord { get; }
        internal string? VolumeAction { get; }

        internal bool FromVolume => VolumeChord is not null;

        internal bool IsChanged => !FromVolume || Off || !Chord.SameAs(VolumeChord!) || !string.Equals(Action, VolumeAction, StringComparison.Ordinal);

        /// <summary>"volume", "changed", "off" or "yours".</summary>
        internal string Source => !FromVolume ? "yours" : Off ? "off" : IsChanged ? "changed" : "volume";

        /// <summary>Puts a volume row back to the volume's binding.</summary>
        internal void Restore()
        {
            if (!FromVolume)
                return;
            Chord = VolumeChord!;
            Action = VolumeAction!;
            Off = false;
        }
    }

    /// <summary>
    /// The state behind the Edit Hotkeys window (review q001983): the volume's hotkeys and actions, the user's changes to
    /// them, and why a row would not work. <see cref="ToUserHotkeys"/> turns the rows back into the changes saved in
    /// <c>UserHotkeys.xml</c> (<see cref="UserHotkeys"/>); the volume's own file is never written.
    /// </summary>
    internal sealed class HotkeyEditorModel
    {
        private readonly List<XElement> _volumeActions;
        private readonly Func<Keys, string?> _reservedBy;
        private readonly Func<XElement, string?> _actionProblem;

        /// <param name="volumeSettings">The volume's settings file (no user changes).</param>
        /// <param name="user">The user's saved changes.</param>
        /// <param name="reservedBy">What owns a chord before the hotkeys see it (the overlay or the viewer), else null.</param>
        /// <param name="actionProblem">Why an action cannot run from a hotkey (e.g. a shape a hotkey cannot place), else null.</param>
        internal HotkeyEditorModel(XDocument volumeSettings, UserHotkeys user, Func<Keys, string?>? reservedBy = null, Func<XElement, string?>? actionProblem = null)
        {
            _reservedBy = reservedBy ?? (_ => null);
            _actionProblem = actionProblem ?? (_ => null);

            XElement? root = volumeSettings.Root;
            XNamespace ns = root?.Name.Namespace ?? UserHotkeys.Ns;
            _volumeActions = root?.Element(ns + "Actions")?.Elements().ToList() ?? [];
            Rows = root?.Element(ns + "Shortcuts")?.Elements(ns + "Hotkey")
                .Select(h => new HotkeyEditorRow(HotkeyChord.From(h), (string?)h.Attribute("Action") ?? "", fromVolume: true))
                .ToList() ?? [];

            // The user's actions under the names the merged settings give them (UserHotkeys.Merge renames a clash).
            Dictionary<string, string> renamed = new(StringComparer.Ordinal);
            foreach (XElement action in user.Actions)
            {
                XElement copy = new(action);
                string name = UserHotkeys.ActionName(copy);
                if (IsVolumeAction(name))
                {
                    renamed[name] = name + UserHotkeys.MineSuffix;
                    copy.SetAttributeValue("Name", renamed[name]);
                }
                UserActions.Add(copy);
            }

            foreach (HotkeyChord removed in user.Removed)
            {
                foreach (HotkeyEditorRow row in Rows.Where(r => r.FromVolume && r.VolumeChord!.SameAs(removed)))
                    row.Off = true;
            }

            foreach (XElement hotkey in user.Hotkeys)
            {
                HotkeyChord chord = HotkeyChord.From(hotkey);
                string action = (string?)hotkey.Attribute("Action") ?? "";
                if (renamed.TryGetValue(action, out string? newName))
                    action = newName;

                // A rebinding of a volume chord shows on that chord's own row.
                HotkeyEditorRow? volumeRow = Rows.FirstOrDefault(r => r.FromVolume && !r.Off && !r.IsChanged && r.Chord.SameAs(chord));
                if (volumeRow is not null)
                    volumeRow.Action = action;
                else
                    Rows.Add(new HotkeyEditorRow(chord, action, fromVolume: false));
            }
        }

        internal List<HotkeyEditorRow> Rows { get; }

        /// <summary>The actions the user made, in the order they were made.</summary>
        internal List<XElement> UserActions { get; } = [];

        internal IReadOnlyList<XElement> VolumeActions => _volumeActions;

        /// <summary>Every action name a hotkey can run: the volume's, then the user's.</summary>
        internal IEnumerable<string> ActionNames =>
            _volumeActions.Concat(UserActions).Select(UserHotkeys.ActionName).Where(n => n.Length > 0).Distinct(StringComparer.Ordinal);

        internal bool IsVolumeAction(string name) => _volumeActions.Any(a => UserHotkeys.ActionName(a) == name);

        internal bool IsUserAction(string name) => UserActions.Any(a => UserHotkeys.ActionName(a) == name);

        /// <summary>The action element named <paramref name="name"/> (a user action before a volume one), else null.</summary>
        internal XElement? FindAction(string name) =>
            UserActions.FirstOrDefault(a => UserHotkeys.ActionName(a) == name) ?? _volumeActions.FirstOrDefault(a => UserHotkeys.ActionName(a) == name);

        /// <summary>
        /// Copies the action named <paramref name="name"/> as a user action with a new name ("… (mine)", "… (mine 2)", …),
        /// so its tags or type can be changed without touching the volume's action. Returns the new name, or null when
        /// there is no such action.
        /// </summary>
        internal string? CopyAction(string name)
        {
            XElement? source = FindAction(name);
            if (source is null)
                return null;

            string baseName = name.EndsWith(UserHotkeys.MineSuffix, StringComparison.Ordinal) ? name.Substring(0, name.Length - UserHotkeys.MineSuffix.Length) : name;
            string newName = baseName + UserHotkeys.MineSuffix;
            for (int i = 2; ActionNames.Contains(newName, StringComparer.Ordinal); i++)
                newName = $"{baseName} (mine {i})";

            XElement copy = new(source);
            copy.SetAttributeValue("Name", newName);
            UserActions.Add(copy);
            return newName;
        }

        /// <summary>
        /// Sets <paramref name="attribute"/> of the user action <paramref name="name"/> (a blank value removes an
        /// optional attribute). Renaming follows into the rows that use it. Returns false for a volume action or an
        /// unknown name, or a rename onto a name already used.
        /// </summary>
        internal bool SetUserActionAttribute(string name, string attribute, string? value)
        {
            XElement? action = UserActions.FirstOrDefault(a => UserHotkeys.ActionName(a) == name);
            if (action is null)
                return false;

            value = value?.Trim();
            if (attribute == "Name")
            {
                if (string.IsNullOrEmpty(value))
                    return false;
                if (value != name && ActionNames.Contains(value!, StringComparer.Ordinal))
                    return false;
                action.SetAttributeValue("Name", value);
                foreach (HotkeyEditorRow row in Rows.Where(r => r.Action == name))
                    row.Action = value!;
                return true;
            }

            action.SetAttributeValue(attribute, string.IsNullOrEmpty(value) ? null : value);
            return true;
        }

        /// <summary>Deletes a user action; rows that used it then report it missing.</summary>
        internal bool DeleteUserAction(string name) => UserActions.RemoveAll(a => UserHotkeys.ActionName(a) == name) > 0;

        /// <summary>Adds a hotkey row for <paramref name="chord"/> running <paramref name="action"/>.</summary>
        internal HotkeyEditorRow AddRow(HotkeyChord chord, string action)
        {
            HotkeyEditorRow row = new(chord, action, fromVolume: false);
            Rows.Add(row);
            return row;
        }

        /// <summary>Turns a volume row off, or deletes a row the user added.</summary>
        internal void Remove(HotkeyEditorRow row)
        {
            if (row.FromVolume)
                row.Off = true;
            else
                Rows.Remove(row);
        }

        /// <summary>Back to the volume's hotkeys: user rows and user actions go, volume rows are restored.</summary>
        internal void RestoreAll()
        {
            Rows.RemoveAll(r => !r.FromVolume);
            foreach (HotkeyEditorRow row in Rows)
                row.Restore();
            UserActions.Clear();
        }

        /// <summary>
        /// Why <paramref name="row"/> will not fire as shown, or null when it will: turned off, a key that does not
        /// parse, a chord the overlay or viewer owns, an earlier row on the same chord, a missing action, or an action
        /// a hotkey cannot run.
        /// </summary>
        internal string? ProblemOf(HotkeyEditorRow row)
        {
            if (row.Off)
                return "Turned off";
            if (row.Chord.Key == Keys.None)
                return $"\"{row.Chord.KeyName}\" is not a key name";
            if (_reservedBy(row.Chord.KeyData) is { } owner)
                return $"Not available: used by {owner}";

            HotkeyEditorRow? earlier = Rows.TakeWhile(r => !ReferenceEquals(r, row)).FirstOrDefault(r => !r.Off && r.Chord.SameAs(row.Chord));
            if (earlier is not null)
                return $"Never fires: {earlier.Chord} already runs {earlier.Action}";

            XElement? action = FindAction(row.Action);
            if (action is null)
                return $"No action named \"{row.Action}\"";
            return _actionProblem(action);
        }

        /// <summary>
        /// The user's changes as saved in <c>UserHotkeys.xml</c>: every user action, a <c>Removed</c> for each volume
        /// chord turned off or moved to another key, and a <c>Hotkey</c> for each changed or added binding.
        /// </summary>
        internal UserHotkeys ToUserHotkeys()
        {
            UserHotkeys changes = new();
            changes.Actions.AddRange(UserActions.Select(a => new XElement(UserHotkeys.Ns + a.Name.LocalName, a.Attributes(), a.Nodes())));

            foreach (HotkeyEditorRow row in Rows)
            {
                if (!row.IsChanged)
                    continue;

                if (row.FromVolume && (row.Off || !row.Chord.SameAs(row.VolumeChord!)))
                    AddRemoved(changes, row.VolumeChord!);
                if (row.Off)
                    continue;

                changes.Hotkeys.Add(new XElement(UserHotkeys.Ns + "Hotkey", row.Chord.Attributes(), new XAttribute("Action", row.Action)));
            }

            return changes;

            static void AddRemoved(UserHotkeys changes, HotkeyChord chord)
            {
                if (!changes.Removed.Any(c => c.SameAs(chord)))
                    changes.Removed.Add(chord);
            }
        }
    }
}
