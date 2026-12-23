# Add a key, mouse gesture or help entry to a Viking command

Give a Viking command a new key, mouse action or pen action so that the help bar, the F1 help window and the
[keyboard shortcuts page](https://connectomes.pitt.edu/reference/viking/client/shortcuts.html) all list it.

Annotators learn what a tool does from the help bar under the viewer. A key with no help line goes unused, and a help
line with no handler makes the tool look broken while someone is tracing. So in Viking a key is handled only through a
`KeyBinding` table: one row holds both the help entry and the handler. Mouse and pen gestures cannot be a table, so
their help is listed by hand next to the handler. The `help-entries` rule (`.cursor/rules/help-entries.mdc`) says the
same for agents; the tests that enforce it are on
[Viking repository checks in the client tests](https://github.com/jamesra/Viking/blob/dev/guides/reference/viking-repository-checks-in-the-client-tests.md).

Work in the `Net4.8` checkout. `dev` has none of this help code (`HelpEntry`, `KeyBinding`, the help bar), so the
change is not ported ([Port a `Net4.8` client fix to `dev`](https://github.com/jamesra/Viking/blob/dev/guides/how-to/port-a-net48-client-fix-to-dev.md)).

## Steps

The worked example is `MeasureCommand` (`Clients/Viking/MeasurementExtension/MeasureCommand.cs`), a small command
with mouse help, held-modifier help and the default keys.

1. **Pick a key nothing else takes.** The [keyboard shortcuts page](https://connectomes.pitt.edu/reference/viking/client/shortcuts.html) lists
   every bound key and, under "Free keys", the keys free while no command runs. Alt combinations and F10 are not
   offered: Windows uses them for the menus. Keys are offered to three tables in this order, and the first to handle a
   key keeps it:

   | Table | Where | Works |
   |---|---|---|
   | Viewer keys | `SectionViewerControl.KeyTable` (`Clients/Viking/NGVV/UI/Controls/SectionViewerControl.cs`) | Whatever command runs. A command never sees a key this table handled (for example `Z`, `F1`, `Ctrl+G`, `Space`). |
   | Annotation overlay keys | `AnnotationOverlay.OverlayKeyTable` (`Clients/Viking/WebAnnotation/UI/AnnotationOverlay.cs`) | Whatever command runs. Rows made with `Unhandled(...)` run and still pass the key on, so a command can bind the same key (`F5`, `Enter`). |
   | Command keys | the command's `KeyTable` (`Command.DefaultKeyTable` plus its own rows) | Only while that command runs, and only for keys the two tables above left unhandled. |

   The annotation hotkeys in `UserSettings.xml` come after these and work only while no command runs.

2. **Check the key has a `HelpInput` member** (`Clients/Common/UI/HelpEntry.cs`): letters, digits, `F1` to `F12`,
   `Plus`, `Minus`, `NumStar` and the named keys (`Escape`, `Enter`, `Delete`, `PageUp`, ...). `Plus`, `Minus` and
   the digits also match the number pad, and `Arrows` matches all four arrow keys. For a key with no member, either use
   `HelpInput.Other` with the WinForms key name in `Label`, or add a member to `HelpInput` in the place it should sort
   and match it to its `Keys` in `HelpInputKeys.Matches` (`Clients/Viking/NGVV/UI/KeyBinding.cs`), the only place
   that maps one to the other.

3. **Add a row to the command's key table.** Override `KeyTable`, put your rows first and keep the default rows
   (cancel, section steps, magnification, moving the view) after them. Cache the array: the property is read on every
   key press.

   % check: skip fragment of a C# class, not a runnable example
   ```csharp
   private KeyBinding[]? _measureKeyTable;

   protected override IReadOnlyList<KeyBinding> KeyTable => _measureKeyTable ??=
   [
       KeyBinding.Do(HelpEntry.For(HelpInput.Backspace, "Remove the last point"), _ => RemoveLastPoint()),
       .. DefaultKeyTable,
   ];
   ```

   `RemoveLastPoint` is a made-up handler; `MeasureCommand` has no keys of its own. Real tables:
   `SegmentationCommand.KeyTable` (a conditional Escape) and `SegmentationPaintCommand.KeyTable` (rows that check
   modifiers themselves).

   | You want | Write |
   |---|---|
   | A key with Ctrl, Shift or Alt | `HelpEntry.For(HelpInput.Z, "Undo the last stroke", HelpModifiers.Ctrl)`. Without `anyModifiers: true` the row matches exactly those modifiers. |
   | Two keys that do the same thing | `new HelpEntry("Continue the trace", HelpModifiers.None, [HelpInput.F3, HelpInput.Enter])`; the help draws them as `F3 / Enter`. |
   | A key that works only some of the time | `KeyBinding.Do(..., when: () => HasPlacementFallback)`. While the condition is false the row is neither handled nor listed. |
   | Your own Escape | Put your Escape row before `.. DefaultKeyTable`, or drop the default one (`SegmentationMaskEditCommand`). |
   | Let the key go on when your handler declines | `new KeyBinding(help, e => { if (e.Control) return false; Accept(); return true; })`. A handler that returns false leaves the key unhandled. |
   | A key that switches something on or off | `.AsToggle()`, and name the thing, not the action: `"Pen Mode"`, not `"Toggle Pen Mode"`. The help draws ⇌ before it. |

   Never add `if (e.KeyCode == ...)` or `switch (e.KeyCode)` in the command: `HelpCoverageTests` fails on it. Holding
   Ctrl or Shift on its own to change the cursor is allowed.

4. **List mouse and pen gestures next to their handler.** Put a `static readonly HelpEntry[]` beside the
   `OnMouseDown`, `OnMouseWheel` or pen handler it describes, and change both in the same commit. From
   `MeasureCommand`:

   % check: skip fragment of a C# class, not a runnable example
   ```csharp
   private static readonly HelpEntry[] MeasureHelp =
   [
       HelpEntry.For(HelpInput.LeftClick, "Start measuring from this point"),
       HelpEntry.For(HelpInput.RightClick, "Finish measuring"),
       new("Hold to measure a horizontal line", HelpModifiers.Shift),
       new("Hold to measure a vertical line", HelpModifiers.Ctrl),
   ];
   ```

   - A held modifier that changes a gesture is an entry with modifiers and no input, as in the last two rows.
   - `where:` names the target: `HelpEntry.For(HelpInput.LeftDoubleClick, "Finalize and create annotation", where: "on a blue point")`.
   - `HelpEntry.Text("Move the mouse to set the circle's radius")` is a plain instruction line; plain lines are shown
     first, in the order given (`ResizeCircleCommand`).

5. **Publish the help.** A command that implements no help interface shows only its keys. To show the mouse and pen
   entries too, implement `IHelp` and `IObservableHelp` and join the lists, as `MeasureCommand` does:

   % check: skip fragment of a C# class, not a runnable example
   ```csharp
   public class MeasureCommand : Viking.UI.Commands.Command, Viking.Common.IHelp, Viking.Common.IObservableHelp
   {
       public override string Purpose => "Measure";

       public virtual HelpEntry[] Help => [.. MeasureHelp, .. KeyHelp];

       public ObservableCollection<HelpEntry> ObservableHelp => new(this.Help);
       // ...
   }
   ```

   `Purpose` is the name the help window shows after "Active command"; without it the class name is split into
   words. `KeyHelp` lists the key table's rows that apply now. Don't sort the entries: `HelpEntry.Arrange` puts plain
   text first, then keyed entries in `HelpInput` order.

6. **Place it in the help window, if it is not the command's own.** Entries go under "Active command" by default.
   `.In(HelpSection.AlwaysActive)` lists an entry under "Always active" (the default keys use it),
   `.InGroup("Structure tags")` puts it under a heading inside its section, and `.Indented()` sets it under the plain
   line above it.

7. **Look at it without starting Viking.** The `wpf-offscreen-preview` skill (`.cursor/skills/wpf-offscreen-preview`)
   renders the help bar or the help window's content from the built `Viking.UI.WPF` to a PNG. Build
   `Clients/Viking.UI.WPF/Viking.UI.WPF.csproj` first, and build the entries in the script the way step 5 does.

   ![](https://connectomes.pitt.edu/_static/figures/viking-help/measure-help-window.png)

:alt: Viking's help window for the Measure command. Under "Active command: Measure", four rows: Shift keycap, hold to measure a horizontal line; Ctrl keycap, hold to measure a vertical line; mouse icon "click", start measuring from this point; mouse icon "right click", finish measuring. Under "Always active", the default command keys: = and Shift = step up one or ten sections, minus and Shift minus step down, the arrow keys move the view, Esc cancels the command, Home rounds the magnification to the nearest power of 2, PgDn zooms out, PgUp zooms in.

   The help window for `MeasureCommand`, drawn from its `MeasureHelp` and `Command.DefaultKeyTable` without starting
   Viking. In Viking, "Always active" also lists the viewer's and the annotation overlay's keys.

8. **Run the checks.** Build, then run the help and key tests:

   % check: skip needs a Viking Net4.8 checkout and Windows
   ```powershell
   dotnet build Clients/Viking/VikingCoreTests/VikingCoreTests.csproj
   dotnet test Clients/Viking/VikingCoreTests/VikingCoreTests.csproj --no-build --filter "FullyQualifiedName~HelpCoverageTests|FullyQualifiedName~KeyBindingTests|FullyQualifiedName~HelpEntryTests|FullyQualifiedName~HelpWindowLayoutTests"
   ```

   `HelpEntryTests` is in `Clients/CommonTests`; run that project too if you changed `HelpEntry.cs`. What each test
   checks and its failure messages: [Viking repository checks in the client tests](https://github.com/jamesra/Viking/blob/dev/guides/reference/viking-repository-checks-in-the-client-tests.md).
   Then try the key in Viking itself.

9. **Add a changelog bullet** in the same commit, saying what the key does for the annotator
   ([The Viking user changelog](../reference/the-viking-user-changelog.md)).

10. **Push `Net4.8`.** The keyboard shortcuts page is generated from the `KeyBinding` tables and `UserSettings.xml` of
    the pushed branch (`scripts/viking_shortcuts.py`), so it lists the key after the next site build. Rows inside
    `#if DEBUG` are left out, as release builds don't have them. To see the page before you push, build this site
    locally: `scripts/pull_reference.py` reads your local checkout when there is one.

## Troubleshooting

| What you see | Cause | Fix |
|---|---|---|
| The key does nothing while your command runs. | The viewer's or the annotation overlay's table handled it first. | Pick another key (step 1). |
| The key works but the help bar does not list it. | The row has a `when:` condition that is false, or the command's `Help` leaves out `KeyHelp`. | Check the condition; join `KeyHelp` into `Help` (step 5). |
| The help bar lists only keys, not the mouse entries. | The command implements neither `IHelp` nor `IObservableHelp`. | Step 5. |
| The key fires with Ctrl held when it should not, or not at all with Shift held. | The row matches exactly its `HelpEntry` modifiers unless `anyModifiers: true`. | Set the modifiers on the entry, or use `anyModifiers: true` and check `e.Control` in the handler. |
| The key fires twice, or the character also reaches a text box. | It is handled outside the table. | Move it into the table; `KeyBindings.TryDispatch` marks the key handled and suppresses its key press. |
| `Key tests outside a KeyBinding table (help-entries.mdc):` | A `KeyCode` test in the command. | Move it into `KeyTable` (step 3). |
| `OnMouseWheel handles input but its help lists none of HelpInput.Wheel` (or another handler) | A wheel, double-click or pen handler with no matching help entry in code; comments do not count. | Add the entry next to the handler (step 4). |
| `EveryKeyInputRoundTripsThroughFromKey` fails | A new `HelpInput` member is not matched in `HelpInputKeys.Matches`. | Step 2. |

## Related pages

- [Viking repository checks in the client tests](https://github.com/jamesra/Viking/blob/dev/guides/reference/viking-repository-checks-in-the-client-tests.md): every
  guard test and its failure message.
- [Viking client test projects on each branch](https://github.com/jamesra/Viking/blob/dev/guides/reference/viking-client-test-projects-on-each-branch.md): where the
  tests are and how to run them.
- [Keyboard shortcuts](https://connectomes.pitt.edu/reference/viking/client/shortcuts.html): every bound key and the free ones.
