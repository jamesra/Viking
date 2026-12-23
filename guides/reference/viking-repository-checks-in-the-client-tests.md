# Viking repository checks in the client tests

The client tests that read the Viking source tree itself, what each one enforces when you add a hotkey, a command key,
a mouse gesture, a user setting or a preference, and how to make it pass.

These tests stop the help an annotator reads from disagreeing with what Viking does. A key with no help line goes
unused; a help line with no handler, a hotkey that never fires, or a "Reset to Defaults" that saves different values
from a new install all look to an annotator like a tracing tool that misbehaves.

## Where they are and how to run them

| Test class | Branches |
|---|---|
| `HelpCoverageTests` | `Net4.8` |
| `KeyBindingTests` | `Net4.8` |
| `UserSettingsSchemaTests` | `Net4.8` |
| `ViewerPreferencesDefaultsTests` | both |
| `ViewerPreferencesDialogViewModelTests` (two `_Agree...` tests) | both; `dev` has only `OverlayAndPidDefaults_...` |
| `ChangelogTests` | both |
| `OverlayHotkeysTests` | both; `RepoHotkeyHelpHasNoUnavailableHotkey` is only on `Net4.8` |
| `UserSettingsHotkeysTests` | `dev` |
| `AnnotationPreferencesResetToDefaultsTests` | both |

The first six are in `Clients/Viking/VikingCoreTests`, the last three in `Clients/Viking/WebAnnotationTests`.

`dev` has none of the help bar code (`HelpEntry`, `KeyBinding`), so the help checks exist only on `Net4.8`, where new
UI work starts. `VikingCoreTests` targets `net48` on `Net4.8` and `net48;net10.0-windows` on `dev`.

They run with the client tests ([Build and test the tools from source: Viking client](../how-to/build-and-test-from-source.md#viking-client-net48)).
To run only the repository checks in a `Net4.8` checkout:

% check: skip needs a Viking Net4.8 checkout and Windows
```powershell
dotnet test Clients/Viking/VikingCoreTests/VikingCoreTests.csproj --filter "FullyQualifiedName~HelpCoverageTests|FullyQualifiedName~UserSettingsSchemaTests|FullyQualifiedName~ViewerPreferences|FullyQualifiedName~ChangelogTests|FullyQualifiedName~KeyBindingTests"
dotnet test Clients/Viking/WebAnnotationTests/WebAnnotationTests.csproj --filter "FullyQualifiedName~OverlayHotkeysTests|FullyQualifiedName~AnnotationPreferencesResetToDefaultsTests"
```

**Finding the source tree.** The tests walk up from the test binaries to the first folder that holds
`VikingChangelog.md` and read files from there (`ChangelogTests.FindRepositoryRoot`). If none is found, the test is
inconclusive, not failed. `OverlayHotkeysTests` and `UserSettingsHotkeysTests` look for
`Clients/Viking/WebAnnotation/UserSettings.xml` beside their own source file first. So run them from a checkout, not
from copied binaries.

## When you add a key to a command or view

**Rule** (`help-entries` rule, `.cursor/rules/help-entries.mdc` on `Net4.8`): a key is handled only through a
`KeyBinding` table. Each row is a `HelpEntry` (the help line) plus its handler, so the help bar, the F1 window and the
[keyboard shortcuts page](https://connectomes.pitt.edu/reference/viking/client/shortcuts.html) all list it.

**Check:** `HelpCoverageTests.KeysAreHandledOnlyThroughKeyBindingTables`. It scans the `.cs` files (not
`.Designer.cs`) under:

- `Clients/Viking/WebAnnotation/UI` and `Clients/Viking/WebAnnotation/View`
- `Clients/Viking/NGVV/UI/Command`
- `Clients/Viking/NGVV/UI/Controls/SectionViewerControl.cs`
- `Clients/Viking/MeasurementExtension`
- `Clients/Viking/LocalBookmarks`

It fails on any `e.KeyCode`, `e.KeyData` or `e.KeyChar` (or `args.`) compared with `==`, `!=` or `is`, and on any
`switch` over them. Comparisons with a modifier key on its own (`Keys.Control`, `ControlKey`, `ShiftKey`, `Menu`,
`LControlKey`, `RControlKey`) are allowed: tracking a held Ctrl is state, not a command. Comments are ignored.

**To satisfy it** in a command, override `KeyTable` and keep the default rows:

% check: skip fragment of a C# class, not a runnable example
```text
protected override IReadOnlyList<KeyBinding> KeyTable => _myKeyTable ??=
[
    KeyBinding.Do(HelpEntry.For(HelpInput.Escape, "Cancel the outline"), _ => Cancel()),
    .. DefaultKeyTable,
];
```

Put a command's own Escape row before the default one. A row with a `when:` condition is neither handled nor listed
while the condition is false. A new `HelpInput` member also goes in `HelpInputKeys` (`Clients/Viking/NGVV/UI/KeyBinding.cs`),
the only place a `HelpInput` is matched to WinForms `Keys`; `KeyBindingTests.EveryKeyInputRoundTripsThroughFromKey`
fails if it is missing there.

## When you add a mouse wheel, double-click or pen handler

**Check:** `HelpCoverageTests.MouseAndPenHandlersListTheirInputs`, over the same folders. A class whose override
does more than call the base handler must name the matching input somewhere in its file or a base class's file:

| Handler | Must mention one of |
|---|---|
| `OnMouseWheel` | `HelpInput.Wheel` |
| `OnMouseHWheel` | `HelpInput.TiltWheel` |
| `OnMouseDoubleClick` | `HelpInput.LeftDoubleClick`, `HelpInput.RightDoubleClick` |
| `OnPenContact` | `HelpInput.Pen`, `HelpInput.PenContact` |

**To satisfy it**, list the gesture in a `static readonly HelpEntry[]` next to the handler, in the same commit, for
example `new("Zoom", HelpModifiers.None, [HelpInput.Wheel])`. Left and right clicks and drags are not checked by the
test; the rule still asks for their help entries.

The check is textual: it looks for the name in code (comments are stripped first), not for the entry reaching the
help bar.

## When you add or change an annotation hotkey

Annotation hotkeys live in `Clients/Viking/WebAnnotation/UserSettings.xml` (`<Hotkey KeyName="..." Action="..."/>`).
The server copy a volume uses can differ.

| Test (both branches unless noted) | Fails when |
|---|---|
| `OverlayHotkeysTests.EveryRepoHotkeyNamesAReadableKey` | `KeyName` is not a WinForms `Keys` name. |
| `OverlayHotkeysTests.NoTwoRepoHotkeysShareAChord` | Two hotkeys have the same key and modifiers; only the first fires. |
| `OverlayHotkeysTests.NoRepoHotkeyIsShadowedByAnOverlayKey` | The chord is one the annotation overlay handles first (`OverlayHotkeys.IsReserved`), for example F6, F11, Ctrl+Z, Shift+Tab. |
| `OverlayHotkeysTests.RepoHotkeyHelpHasNoUnavailableHotkey` (`Net4.8`) | The help would mark a hotkey "not available". |
| `UserSettingsSchemaTests.DefaultUserSettingsXmlIsValidPerSchema` (`Net4.8`) | `UserSettings.xml` does not validate against `WebAnnotationUserSettings.xsd`. |
| `UserSettingsSchemaTests.DefaultUserSettingsUseOnlyHandledAnnotationTypes` (`Net4.8`) | An action uses an `AnnotationType` Viking does not place (only `Circle`, `OpenCurve`, `ClosedCurve`, `CurvePolygon` are placed). |
| `UserSettingsSchemaTests.DefaultUserSettingsActionNamesAreUniquePerType` (`Net4.8`) | Two actions of one element type share a `Name`; a hotkey naming it uses the first. |
| `UserSettingsHotkeysTests` (`dev`) | Jotunn resolves the default shortcuts differently, for example `C` no longer creates a circle. |

**To satisfy them,** pick a free chord: the [keyboard shortcuts page](https://connectomes.pitt.edu/reference/viking/client/shortcuts.html) lists every bound key.

## When you change `WebAnnotationUserSettings.xsd`

**Check:** `UserSettingsSchemaTests.GeneratedCsFileContainsAllSchemaElementsAttributesAndEnumValues`. Every global
element name, every attribute on a global element and every enumeration value (for example a new `AnnotationType`)
must appear as a quoted string in the generated LinqToXsd class `Clients/Viking/WebAnnotation/webannotationusersettings.cs`.

**To satisfy it,** add the new names to `webannotationusersettings.cs` and commit both files together. Then
`UserSettings.xml` must still validate (the test in the table above).

### Regenerating the class (untested)

This procedure has not been run for this page; check the output before you commit it.

Both branches carry LinqToXsd 2.0.2 (a .NET Framework tool) in `Clients/Libs/LinqToXSD/2.0.2`, with
`GenerateWebAnnotations.cmd`, which runs, from that folder:

% check: skip untested; a .cmd line, not checked against the code
```text
linqtoxsd ..\..\..\Viking\WebAnnotation\webannotationusersettings.xsd
```

The committed `webannotationusersettings.cs` started as that output but has been edited by hand since (nullable
annotations and IDE fixes), so a regenerated file overwrites those edits. Where the tool writes its output is not
known. Either regenerate into a scratch folder and copy across only the new members, or add them by hand following
the existing ones; the test above checks only that each name appears.

## When you add or change a viewer preference

Viewer preferences (Viewer Preferences dialog) are user settings of the `VikingCore` project (`Clients/Viking/NGVV`).
A new install takes its value from the `DefaultSettingValue` attribute in `Properties/Settings.Designer.cs`. The
dialog's **Reset to Defaults** takes it from a `Default...` constant on `ViewerPreferencesDialogViewModel`.

| Test | Fails when |
|---|---|
| `ViewerPreferencesDefaultsTests.EveryDefaultConstantHasASetting` | A public `Default<X>` constant on the view model has no setting named `<X>` or `SectionNumberOverlay<X>`. |
| `ViewerPreferencesDefaultsTests.EveryResetValueIsTheInstallDefault` | A `Default<X>` constant differs from its setting's `DefaultSettingValue`. |
| `ViewerPreferencesDialogViewModelTests.OverlayAndPidDefaults_AgreeAcrossViewModelAppConfigAndSettings` | A section number overlay or PID default differs between the constant, `app.config`, `Properties/Settings.settings` and `Settings.Designer.cs`. |
| `ViewerPreferencesDialogViewModelTests.OverlayOnOffDefaults_AgreeAcrossViewModelAppConfigAndSettings` (`Net4.8`) | The same for the two overlay on/off settings. |

**To satisfy them,** change the value in all four places in one commit. `ViewerPreferencesDefaultsTests` finds every
public `Default...` constant itself, so name a new constant `Default<setting name>` (or `Default<X>` for a
`SectionNumberOverlay<X>` setting) and it is checked.

## When you add or change an annotation preference

Annotation preferences are user settings of `WebAnnotation` (`WebAnnotation.Properties.Settings`).

**Check:** `AnnotationPreferencesResetToDefaultsTests.EveryResetValueMatchesTheShippedSettingDefault`. It finds the
pairs itself: every setting with a `DefaultSettingValue` that has a property of the same name on
`AnnotationPreferencesDialogViewModel` must get that value from **Reset to Defaults**. Name the view model property
after the setting and it is checked.

`BuildDependentDefaults` in the test leaves out the settings whose default depends on the build (Debug builds default
some overlay options on). `RequiredMatches` names settings that must take part, so the test cannot pass by comparing
nothing.

## When you make a change users can see

Add a bullet to `VikingChangelog.md`: [The Viking user changelog](https://github.com/jamesra/Viking/blob/Net4.8/guides/reference/the-viking-user-changelog.md) has the rules and the
`ChangelogTests` failure messages.

## Failure messages

| Message starts | Test | Fix |
|---|---|---|
| `Key tests outside a KeyBinding table (help-entries.mdc):` followed by `<file>:<line>: <code>` | `KeysAreHandledOnlyThroughKeyBindingTables` | Move the key into the class's `KeyBinding` table. |
| `<file>: OnMouseWheel handles input but its help lists none of HelpInput.Wheel` (or another handler) | `MouseAndPenHandlersListTheirInputs` | Add a `HelpEntry` with that input next to the handler. |
| `the command sources were not found` | `MouseAndPenHandlersListTheirInputs` | Fewer than 21 source files found: run from a checkout, or update `Folders` after moving the command code. |
| `UserSettings.xml does not conform to WebAnnotationUserSettings.xsd:` | `DefaultUserSettingsXmlIsValidPerSchema` | Fix the element or attribute named in the next line. |
| `The following schema names are absent from webannotationusersettings.cs` | `GeneratedCsFileContainsAllSchemaElementsAttributesAndEnumValues` | Regenerate the class from the schema. |
| `Unreadable KeyName:` | `EveryRepoHotkeyNamesAReadableKey` | Use a `Keys` member name (`D1`, `OemPeriod`, `F8`). |
| `Only the first of these fires:` | `NoTwoRepoHotkeysShareAChord` | Give one hotkey another chord. |
| `Handled by AnnotationOverlay before the shortcuts:` | `NoRepoHotkeyIsShadowedByAnOverlayKey` | Choose a chord the overlay does not reserve. |
| `AnnotationType values Viking does not place:` | `DefaultUserSettingsUseOnlyHandledAnnotationTypes` | Use one of the four placed types. |
| `Repeated action names:` | `DefaultUserSettingsActionNamesAreUniquePerType` | Rename one of the actions, and the hotkeys that name it. |
| `No user setting for: <constant>` | `EveryDefaultConstantHasASetting` | Rename the constant `Default<setting name>`, or add the setting. |
| `<constant> vs <setting>` | `EveryResetValueIsTheInstallDefault` | Make the constant equal the `DefaultSettingValue`. |
| `app.config <setting>`, `Settings.settings <setting>` or `Settings.Designer.cs <setting>` | `..._AgreeAcrossViewModelAppConfigAndSettings` | Set the same value in the file named. |
| `Setting not compared: <name>` | `EveryResetValueMatchesTheShippedSettingDefault` | The view model property was renamed or removed; restore the name match. |
| A setting name (assert message) | `EveryResetValueMatchesTheShippedSettingDefault` | Make `ResetToDefaults` give the setting's `DefaultSettingValue`. |

## Related pages

- [Viking's architecture tests](vikings-architecture-tests.md): the `dev` checks on project references.
- [Port a `Net4.8` client fix to `dev`](../how-to/port-a-net48-client-fix-to-dev.md): the help checks exist on
  `Net4.8` only, so a port is checked on `dev` by the tests of the code it touches.
- [Keyboard shortcuts](https://connectomes.pitt.edu/reference/viking/client/shortcuts.html): the page generated from the same `KeyBinding` tables and
  `UserSettings.xml`.
