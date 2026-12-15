using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Xml.Linq;
using rogue1.codepharm.net.XSD.WebAnnotationUserSettings.xsd;

namespace WebAnnotation
{
    /// <summary>
    /// A key plus its modifiers as a <c>&lt;Hotkey&gt;</c> element names it (<c>KeyName</c>, <c>Ctrl</c>, <c>Shift</c>,
    /// <c>Alt</c>). Two chords are the same when their keys parse to the same <see cref="Keys"/> value (so "1" and "D1"
    /// match), or, for names that do not parse, when the names match ignoring case.
    /// </summary>
    internal sealed record HotkeyChord(string KeyName, bool Ctrl, bool Shift, bool Alt)
    {
        /// <summary>The key <see cref="KeyName"/> names, or <see cref="Keys.None"/> when it does not parse (as <c>Hotkey.KeyCode</c>).</summary>
        internal Keys Key => ParseKey(KeyName);

        internal static Keys ParseKey(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return Keys.None;
            try
            {
                return new KeysConverter().ConvertFrom(name!.Trim()) is Keys key ? key : Keys.None;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or FormatException)
            {
                return Keys.None;
            }
        }

        internal bool SameAs(HotkeyChord other)
        {
            if (Ctrl != other.Ctrl || Shift != other.Shift || Alt != other.Alt)
                return false;
            Keys mine = Key, theirs = other.Key;
            if (mine != Keys.None || theirs != Keys.None)
                return mine == theirs;
            return string.Equals(KeyName?.Trim(), other.KeyName?.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The chord as <see cref="KeyEventArgs.KeyData"/> holds it.</summary>
        internal Keys KeyData => Key | (Shift ? Keys.Shift : Keys.None) | (Ctrl ? Keys.Control : Keys.None) | (Alt ? Keys.Alt : Keys.None);

        /// <summary>"Ctrl+Shift+R", in the help bar's modifier order.</summary>
        public override string ToString()
        {
            List<string> parts = [];
            if (Ctrl) parts.Add("Ctrl");
            if (Shift) parts.Add("Shift");
            if (Alt) parts.Add("Alt");
            parts.Add(KeyName?.Trim() ?? "");
            return string.Join("+", parts);
        }

        /// <summary>The chord of a <c>&lt;Hotkey&gt;</c> or <c>&lt;Removed&gt;</c> element; missing modifiers are false.</summary>
        internal static HotkeyChord From(XElement element) =>
            new((string?)element.Attribute("KeyName") ?? "", Flag(element, "Ctrl"), Flag(element, "Shift"), Flag(element, "Alt"));

        /// <summary>A chord from a key press; null for a bare modifier key or no key.</summary>
        internal static HotkeyChord? FromKeyData(Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            if (key is Keys.None or Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LControlKey or Keys.RControlKey
                or Keys.LShiftKey or Keys.RShiftKey or Keys.LMenu or Keys.RMenu)
                return null;
            return new HotkeyChord(new KeysConverter().ConvertToInvariantString(key) ?? key.ToString(),
                (keyData & Keys.Control) != 0, (keyData & Keys.Shift) != 0, (keyData & Keys.Alt) != 0);
        }

        /// <summary>The chord's attributes, writing only the modifiers that are set (as the volume files do).</summary>
        internal IEnumerable<XAttribute> Attributes()
        {
            yield return new XAttribute("KeyName", KeyName);
            if (Ctrl) yield return new XAttribute("Ctrl", "1");
            if (Shift) yield return new XAttribute("Shift", "1");
            if (Alt) yield return new XAttribute("Alt", "1");
        }

        private static bool Flag(XElement element, string name)
        {
            string? value = (string?)element.Attribute(name);
            return value is not null && (value.Trim() == "1" || value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// The user's own changes to a volume's annotation hotkeys (review q001983), kept in <c>UserHotkeys.xml</c> beside the
    /// volume's downloaded <c>UserSettings.xml</c>, which a new download replaces. <see cref="Merge"/> lays them over the
    /// volume file; <c>Global.UserSettings</c> is the result, so the overlay's key handling and its help see one list.
    /// <code>
    /// &lt;UserHotkeys xmlns="http://rogue1.codepharm.net/XSD/WebAnnotationUserSettings.xsd"&gt;
    ///   &lt;Actions&gt; any action element of the settings schema, named by the user &lt;/Actions&gt;
    ///   &lt;Hotkey KeyName="R" Ctrl="1" Action="..."/&gt;   binds a chord, replacing the volume's binding of it
    ///   &lt;Removed KeyName="B" Shift="1"/&gt;             turns a volume chord off
    /// &lt;/UserHotkeys&gt;
    /// </code>
    /// </summary>
    internal sealed class UserHotkeys
    {
        internal static readonly XNamespace Ns = "http://rogue1.codepharm.net/XSD/WebAnnotationUserSettings.xsd";

        /// <summary>The suffix <see cref="Merge"/> gives a user action whose name a volume action already has.</summary>
        internal const string MineSuffix = " (mine)";

        /// <summary>Action elements the user made (copies of volume actions with their own name).</summary>
        internal List<XElement> Actions { get; } = [];

        /// <summary>The user's <c>&lt;Hotkey&gt;</c> bindings, in order.</summary>
        internal List<XElement> Hotkeys { get; } = [];

        /// <summary>Volume chords the user turned off.</summary>
        internal List<HotkeyChord> Removed { get; } = [];

        internal bool IsEmpty => Actions.Count == 0 && Hotkeys.Count == 0 && Removed.Count == 0;

        internal static UserHotkeys FromXml(XElement? root)
        {
            UserHotkeys result = new();
            if (root is null)
                return result;

            XElement? actions = root.Element(Ns + "Actions");
            if (actions is not null)
                result.Actions.AddRange(actions.Elements().Select(e => new XElement(e)));
            result.Hotkeys.AddRange(root.Elements(Ns + "Hotkey").Select(e => new XElement(e)));
            result.Removed.AddRange(root.Elements(Ns + "Removed").Select(HotkeyChord.From));
            return result;
        }

        internal XElement ToXml() =>
            new(Ns + "UserHotkeys",
                Actions.Count > 0 ? new XElement(Ns + "Actions", Actions.Select(e => new XElement(e))) : null,
                Hotkeys.Select(e => new XElement(e)),
                Removed.Select(c => new XElement(Ns + "Removed", c.Attributes())));

        /// <summary>
        /// Reads <paramref name="path"/>. A missing file is no changes. An unreadable one is traced and treated as no
        /// changes, so a damaged file never turns the volume's hotkeys off; it is left on disk for the user to look at.
        /// </summary>
        internal static UserHotkeys Load(string path)
        {
            if (!File.Exists(path))
                return new UserHotkeys();
            try
            {
                return FromXml(XDocument.Load(path).Root);
            }
            catch (Exception ex) when (ex is System.Xml.XmlException or IOException or UnauthorizedAccessException)
            {
                Trace.WriteLine($"Your hotkey changes ({path}) could not be read, so the volume's hotkeys are used: {ex.Message}", "Hotkeys");
                return new UserHotkeys();
            }
        }

        /// <summary>Writes the changes to <paramref name="path"/>, or deletes the file when there are none.</summary>
        internal void Save(string path)
        {
            if (IsEmpty)
            {
                if (File.Exists(path))
                    File.Delete(path);
                return;
            }

            new XDocument(ToXml()).Save(path);
        }

        /// <summary>
        /// The volume settings with <paramref name="user"/>'s changes applied, as a new document (the inputs are not
        /// changed):
        /// <list type="number">
        /// <item>Volume hotkeys on a removed chord, or on a chord the user bound, are dropped.</item>
        /// <item>The user's actions are added after the volume's; one whose name a volume action has gets
        /// <see cref="MineSuffix"/>, and the user's hotkeys follow the new name.</item>
        /// <item>The user's hotkeys are added after the volume's.</item>
        /// </list>
        /// </summary>
        internal static XDocument Merge(XDocument volume, UserHotkeys user)
        {
            XDocument merged = new(volume);
            XElement? root = merged.Root;
            if (root is null || user.IsEmpty)
                return merged;

            XNamespace ns = root.Name.Namespace;
            XElement actions = root.Element(ns + "Actions") ?? AddFirst(root, new XElement(ns + "Actions"));
            XElement shortcuts = root.Element(ns + "Shortcuts") ?? Add(root, new XElement(ns + "Shortcuts"));

            HashSet<string> volumeNames = new(actions.Elements().Select(ActionName).Where(n => n.Length > 0), StringComparer.Ordinal);
            Dictionary<string, string> renamed = new(StringComparer.Ordinal);
            foreach (XElement action in user.Actions)
            {
                XElement copy = Renamespace(action, ns);
                string name = ActionName(copy);
                if (volumeNames.Contains(name))
                {
                    string newName = name + MineSuffix;
                    renamed[name] = newName;
                    copy.SetAttributeValue("Name", newName);
                }
                actions.Add(copy);
            }

            List<HotkeyChord> overridden = [.. user.Removed, .. user.Hotkeys.Select(HotkeyChord.From)];
            foreach (XElement hotkey in shortcuts.Elements(ns + "Hotkey").ToList())
            {
                HotkeyChord chord = HotkeyChord.From(hotkey);
                if (overridden.Any(c => c.SameAs(chord)))
                    hotkey.Remove();
            }

            foreach (XElement hotkey in user.Hotkeys)
            {
                XElement copy = Renamespace(hotkey, ns);
                string action = (string?)copy.Attribute("Action") ?? "";
                if (renamed.TryGetValue(action, out string? newName))
                    copy.SetAttributeValue("Action", newName);
                shortcuts.Add(copy);
            }

            return merged;
        }

        /// <summary>
        /// Why the volume settings with <paramref name="changes"/> would not load as settings (a schema error, or a
        /// structure type number that is not a number), else null. The editor checks this before it saves.
        /// </summary>
        internal static string? CheckMerged(XDocument volume, UserHotkeys changes)
        {
            try
            {
                XRoot merged = XRoot.Parse(Merge(volume, changes).ToString());
                foreach (CreateStructureCommandAction action in merged.UserSettings.Actions.CreateStructureCommandAction)
                    _ = action.TypeID;
                return null;
            }
            catch (Exception ex) when (ex is Xml.Schema.Linq.LinqToXsdException or System.Xml.XmlException or FormatException or InvalidCastException)
            {
                return ex.Message;
            }
        }

        internal static string ActionName(XElement action) => ((string?)action.Attribute("Name"))?.Trim() ?? "";

        private static XElement Renamespace(XElement element, XNamespace ns) =>
            new(ns + element.Name.LocalName, element.Attributes(), element.Nodes().Select(n => n is XElement child ? Renamespace(child, ns) : n));

        private static XElement AddFirst(XElement parent, XElement child)
        {
            parent.AddFirst(child);
            return child;
        }

        private static XElement Add(XElement parent, XElement child)
        {
            parent.Add(child);
            return child;
        }
    }
}
