using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using rogue1.codepharm.net.XSD.WebAnnotationUserSettings.xsd;
using WebAnnotation;
using WebAnnotation.UI;

namespace WebAnnotationTests
{
    /// <summary>
    /// Pins the user's own hotkey changes (review q001983): <see cref="UserHotkeys.Merge"/> lays them over the volume's
    /// settings, <see cref="HotkeyEditorModel"/> shows and saves them, and the result loads as settings.
    /// </summary>
    [TestClass]
    public class HotkeyOverridesTests
    {
        private static readonly XNamespace Ns = UserHotkeys.Ns;

        private static XDocument Volume() => new(
            new XElement(Ns + "UserSettings",
                new XElement(Ns + "Actions",
                    new XElement(Ns + "CreateStructureCommandAction", new XAttribute("TypeID", 35), new XAttribute("Name", "Annotate PSD"),
                        new XAttribute("Tags", "Bipolar;Ribbon"), new XAttribute("AnnotationType", "OpenCurve")),
                    new XElement(Ns + "ToggleStructureTagCommandAction", new XAttribute("Name", "Toggle Bipolar Tag"), new XAttribute("Tag", "Bipolar"))),
                new XElement(Ns + "Shortcuts",
                    Hotkey("R", "Annotate PSD", ctrl: true),
                    Hotkey("B", "Toggle Bipolar Tag", shift: true))));

        private static XElement Hotkey(string key, string action, bool ctrl = false, bool shift = false) =>
            new(Ns + "Hotkey", new HotkeyChord(key, ctrl, shift, false).Attributes(), new XAttribute("Action", action));

        private static string[] Bindings(XDocument settings) =>
            settings.Root!.Element(Ns + "Shortcuts")!.Elements(Ns + "Hotkey")
                .Select(h => $"{HotkeyChord.From(h)}={(string?)h.Attribute("Action")}").ToArray();

        [TestMethod]
        public void NoChangesGiveTheVolumeSettings()
        {
            XDocument volume = Volume();
            Assert.IsTrue(XNode.DeepEquals(volume, UserHotkeys.Merge(volume, new UserHotkeys())));
        }

        [TestMethod]
        public void ARemovedChordIsGoneAndAUserBindingReplacesTheVolumeOne()
        {
            UserHotkeys user = new();
            user.Removed.Add(new HotkeyChord("B", false, true, false));
            user.Hotkeys.Add(Hotkey("R", "Toggle Bipolar Tag", ctrl: true));

            XDocument volume = Volume();
            CollectionAssert.AreEqual(new[] { "Ctrl+R=Toggle Bipolar Tag" }, Bindings(UserHotkeys.Merge(volume, user)));
            CollectionAssert.AreEqual(new[] { "Ctrl+R=Annotate PSD", "Shift+B=Toggle Bipolar Tag" }, Bindings(volume), "the volume document is not changed");
        }

        [TestMethod]
        public void AUserActionWithAVolumeActionsNameIsRenamedAndItsHotkeysFollow()
        {
            UserHotkeys user = new();
            user.Actions.Add(new XElement(Ns + "CreateStructureCommandAction", new XAttribute("TypeID", 35), new XAttribute("Name", "Annotate PSD"), new XAttribute("Tags", "Ribbon")));
            user.Hotkeys.Add(Hotkey("P", "Annotate PSD"));

            XDocument merged = UserHotkeys.Merge(Volume(), user);
            CollectionAssert.Contains(Bindings(merged), "P=Annotate PSD (mine)");
            CollectionAssert.Contains(Bindings(merged), "Ctrl+R=Annotate PSD");
            Assert.AreEqual(2, merged.Root!.Element(Ns + "Actions")!.Elements().Count(a => ((string)a.Attribute("Name")!).StartsWith("Annotate PSD")));
        }

        [TestMethod]
        public void ANewVolumeFileKeepsTheUsersChordsAndFollowsTheVolumeElsewhere()
        {
            UserHotkeys user = new();
            user.Hotkeys.Add(Hotkey("R", "Toggle Bipolar Tag", ctrl: true));

            XDocument newer = Volume();
            newer.Root!.Element(Ns + "Shortcuts")!.Add(Hotkey("G", "Annotate PSD"));
            newer.Root!.Element(Ns + "Shortcuts")!.Elements(Ns + "Hotkey").First(h => (string?)h.Attribute("KeyName") == "B").SetAttributeValue("KeyName", "N");

            CollectionAssert.AreEquivalent(new[] { "Shift+N=Toggle Bipolar Tag", "G=Annotate PSD", "Ctrl+R=Toggle Bipolar Tag" }, Bindings(UserHotkeys.Merge(newer, user)));
        }

        [TestMethod]
        public void ChordsMatchByKeyNotSpelling()
        {
            Assert.IsTrue(new HotkeyChord("1", false, false, false).SameAs(new HotkeyChord("D1", false, false, false)));
            Assert.IsTrue(new HotkeyChord("1", false, false, false).SameAs(HotkeyChord.FromKeyData(Keys.D1)!), "a captured key matches the volume's spelling");
            Assert.IsFalse(new HotkeyChord("R", true, false, false).SameAs(new HotkeyChord("R", true, true, false)));
            Assert.AreEqual("Ctrl+Shift+R", HotkeyChord.FromKeyData(Keys.R | Keys.Control | Keys.Shift)!.ToString());
            Assert.IsNull(HotkeyChord.FromKeyData(Keys.ControlKey | Keys.Control), "a bare modifier is not a chord");
        }

        [TestMethod]
        public void TheChangesFileRoundTrips()
        {
            UserHotkeys user = new();
            user.Actions.Add(new XElement(Ns + "ToggleStructureTagCommandAction", new XAttribute("Name", "Mine"), new XAttribute("Tag", "X")));
            user.Hotkeys.Add(Hotkey("R", "Mine", ctrl: true));
            user.Removed.Add(new HotkeyChord("B", false, true, false));

            string path = Path.Combine(Path.GetTempPath(), $"UserHotkeys-{System.Guid.NewGuid():N}.xml");
            try
            {
                user.Save(path);
                UserHotkeys read = UserHotkeys.Load(path);
                Assert.IsTrue(XNode.DeepEquals(user.ToXml(), read.ToXml()));

                new UserHotkeys().Save(path);
                Assert.IsFalse(File.Exists(path), "saving no changes deletes the file");
                Assert.IsTrue(UserHotkeys.Load(path).IsEmpty, "a missing file is no changes");
            }
            finally
            {
                File.Delete(path);
            }
        }

        [TestMethod]
        public void TheEditorSavesOnlyWhatChangedAndReloadsTheSame()
        {
            HotkeyEditorModel model = new(Volume(), new UserHotkeys());
            Assert.IsTrue(model.ToUserHotkeys().IsEmpty);

            // Ctrl+R without the Bipolar tag: copy the action, drop the tag, use the copy.
            HotkeyEditorRow ctrlR = model.Rows.Single(r => r.Chord.ToString() == "Ctrl+R");
            string copy = model.CopyAction(ctrlR.Action)!;
            Assert.AreEqual("Annotate PSD (mine)", copy);
            Assert.IsTrue(model.SetUserActionAttribute(copy, "Tags", "Ribbon"));
            ctrlR.Action = copy;
            model.Remove(model.Rows.Single(r => r.Chord.ToString() == "Shift+B"));

            UserHotkeys changes = model.ToUserHotkeys();
            Assert.AreEqual(1, changes.Actions.Count);
            Assert.AreEqual("Ctrl+R", HotkeyChord.From(changes.Hotkeys.Single()).ToString());
            Assert.AreEqual("Shift+B", changes.Removed.Single().ToString());

            HotkeyEditorModel reloaded = new(Volume(), changes);
            CollectionAssert.AreEqual(new[] { "changed", "off" }, reloaded.Rows.Select(r => r.Source).ToArray());
            Assert.AreEqual(copy, reloaded.Rows[0].Action);

            reloaded.RestoreAll();
            Assert.IsTrue(reloaded.ToUserHotkeys().IsEmpty);
        }

        [TestMethod]
        public void AMovedVolumeHotkeyRemovesItsOldKey()
        {
            HotkeyEditorModel model = new(Volume(), new UserHotkeys());
            model.Rows.Single(r => r.Chord.ToString() == "Shift+B").Chord = new HotkeyChord("F7", false, false, false);

            UserHotkeys changes = model.ToUserHotkeys();
            CollectionAssert.AreEquivalent(new[] { "Ctrl+R=Annotate PSD", "F7=Toggle Bipolar Tag" }, Bindings(UserHotkeys.Merge(Volume(), changes)));
        }

        [TestMethod]
        public void RowsSayWhyTheyWouldNotFire()
        {
            HotkeyEditorModel model = new(Volume(), new UserHotkeys(),
                reservedBy: k => k == Keys.F1 ? "help" : null,
                actionProblem: a => (string?)a.Attribute("AnnotationType") == "Polygon" ? "cannot place" : null);

            Assert.IsNull(model.ProblemOf(model.Rows[0]));
            StringAssert.Contains(model.ProblemOf(model.AddRow(new HotkeyChord("F1", false, false, false), "Annotate PSD")), "used by help");
            StringAssert.Contains(model.ProblemOf(model.AddRow(new HotkeyChord("R", true, false, false), "Toggle Bipolar Tag")), "already runs Annotate PSD");
            StringAssert.Contains(model.ProblemOf(model.AddRow(new HotkeyChord("Q", false, false, false), "Nothing")), "No action named");
            StringAssert.Contains(model.ProblemOf(model.AddRow(new HotkeyChord("Nope", false, false, false), "Annotate PSD")), "not a key name");

            string copy = model.CopyAction("Annotate PSD")!;
            model.SetUserActionAttribute(copy, "AnnotationType", "Polygon");
            Assert.AreEqual("cannot place", model.ProblemOf(model.AddRow(new HotkeyChord("W", false, false, false), copy)));
            Assert.AreEqual("Annotate PSD (mine 2)", model.CopyAction("Annotate PSD"));
        }

        [TestMethod]
        public void TheShippedSettingsWithAUserCopyStillLoad()
        {
            XDocument shipped = XDocument.Load(ShippedSettingsPath());
            HotkeyEditorModel model = new(shipped, new UserHotkeys());
            HotkeyEditorRow ctrlR = model.Rows.First(r => r.Chord.ToString() == "Ctrl+R");
            string copy = model.CopyAction(ctrlR.Action)!;
            model.SetUserActionAttribute(copy, "Tags", "Ribbon;Glutamate");
            ctrlR.Action = copy;

            UserHotkeys changes = model.ToUserHotkeys();
            Assert.IsNull(UserHotkeys.CheckMerged(shipped, changes));

            XRoot merged = XRoot.Parse(UserHotkeys.Merge(shipped, changes).ToString());
            Hotkey bound = merged.UserSettings.Shortcuts.Hotkey.Single(h => h.KeyName == "R" && h.Ctrl && !h.Shift);
            Assert.AreEqual(copy, bound.Action);
            CreateStructureCommandAction action = merged.UserSettings.Actions.CreateStructureCommandAction.Single(a => a.Name == copy);
            CollectionAssert.AreEqual(new[] { "Ribbon", "Glutamate" }, action.AttributeList);
        }

        [TestMethod]
        public void ABadTypeNumberIsRefusedBeforeSaving()
        {
            HotkeyEditorModel model = new(Volume(), new UserHotkeys());
            string copy = model.CopyAction("Annotate PSD")!;
            model.SetUserActionAttribute(copy, "TypeID", "abc");
            Assert.IsNotNull(UserHotkeys.CheckMerged(Volume(), model.ToUserHotkeys()));
        }

        private static string ShippedSettingsPath([CallerFilePath] string thisSourceFile = "") =>
            Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisSourceFile) ?? "", @"..\WebAnnotation\UserSettings.xml"));
    }
}
