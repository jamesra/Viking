# Add a Viking user setting or preference end to end

Add a value that Viking remembers for each user, and show it in **Viewer Preferences** or **Annotation Preferences**,
so that a new install, **Reset to Defaults** and the guard tests all agree on its default.

A preference that resets to a different value from a new install looks to an annotator like a tracing tool that
changed by itself. Some annotation preferences also shape what is saved (the pen simplify threshold and the
segmentation settings decide the polygon a stroke or a mask becomes), so a wrong default changes the outlines of
new annotations. Hence one default, kept in step in every place below and checked by tests.

Work in the `Net4.8` checkout: new UI starts there and is ported to `dev` later
([Port a `Net4.8` client fix to `dev`](https://github.com/jamesra/Viking/blob/dev/guides/how-to/port-a-net48-client-fix-to-dev.md)).

## Choose where the value lives

| The value is | Class and folder | Dialog |
|---|---|---|
| How the viewer draws or loads images (section number overlay, texture loading) | `Viking.Properties.Settings` in `Clients/Viking/NGVV/Properties` (project `VikingCore`) | Viewer Preferences (`Clients/Viking.UI.WPF/Forms`) |
| How annotations are drawn, edited or segmented | `WebAnnotation.Properties.Settings` in `Clients/Viking/WebAnnotation/Properties` | Annotation Preferences (`Clients/WebAnnotationWPFControls/Forms`) |
| An annotation hotkey or a create-structure action, the same for everyone on a volume | `UserSettings.xml`, checked against `WebAnnotationUserSettings.xsd` | none: see [A per-volume hotkey or action](#a-per-volume-hotkey-or-action) |

Both settings classes are user-scoped .NET settings saved in each Windows account's `user.config`. Both projects are
libraries, so .NET never reads their `app.config` at run time: **the `DefaultSettingValue` attribute is the default a
new install gets.**

The worked example is the **Barrel button** annotation preference (setting `BarrelButton`, commit `09216bfa8`). For a
viewer preference, read `TextureLoadingWindow` the same way.

## Steps

1. **Add the setting with its default.** Either add a `<Setting>` to `Properties/Settings.settings` and the matching
   property to `Properties/Settings.Designer.cs` by hand (as `BarrelButton` did), or, in `WebAnnotation`, write the
   property in a hand-kept partial file such as `Properties/Settings.LocationLinks.cs`:

   % check: skip fragment of a C# partial class, not a runnable example
   ```text
   [global::System.Configuration.UserScopedSettingAttribute()]
   [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
   [global::System.Configuration.DefaultSettingValueAttribute("Barrel")]
   public string BarrelButton
   {
       get => (string)this[nameof(BarrelButton)];
       set => this[nameof(BarrelButton)] = value;
   }
   ```

   `VikingCore.csproj` runs `SettingsSingleFileGenerator` on `Settings.settings`, so saving that file in Visual Studio
   rewrites `Settings.Designer.cs`; keep the two in step either way. Leave `app.config` alone unless the setting is
   a section number overlay or PID setting, which the tests also compare there (step 6).

2. **Read and save it in one place.** Annotation settings go through `Global.AnnotationSettings`
   (`Clients/Viking/WebAnnotation/Global.cs`), a static class with one property per setting that clamps the value, sets
   `Properties.Settings.Default.<Name>` and calls `Save()`. Viewer settings are read from
   `Viking.Properties.Settings.Default` where they are used. A new version keeps the saved values without any work
   from you: `UpgradeFromPreviousVersionIfNeeded` (WebAnnotation) and `UpgradeIfNeeded` (VikingCore) copy them
   forward on the first start.

3. **Add it to the dialog's view model.** In `AnnotationPreferencesDialogViewModel` or
   `ViewerPreferencesDialogViewModel`, add:

   - a field and an `_original` field;
   - a public property that clamps or cleans the value and raises `OnPropertyChanged`;
   - a parameter of `LoadCurrentSettings` that sets both fields;
   - a line in `Apply` (`_original = current`), in `RevertToOriginal` (`current = _original`) and in
   `ResetToDefaults`.

   Name things so the guard tests find them. Annotation Preferences: **name the property exactly as the setting**
   (`BarrelButton`). Viewer Preferences: **put the default in a `public const Default<setting name>`** (or
   `Default<X>` for a `SectionNumberOverlay<X>` setting) and use that constant in `ResetToDefaults`; a literal there
   is not checked.

4. **Add the control** to `AnnotationPreferencesDialog.xaml` or `ViewerPreferencesDialog.xaml`, bound with
   `Mode=TwoWay`, with a short grey line under it that says what it changes. Ranges come from the view model
   (`TextureLoadingWindowMinimum`, `...Maximum`). To look at the layout without starting Viking, use the
   `wpf-offscreen-preview` skill (`.cursor/skills/wpf-offscreen-preview/SKILL.md`).

5. **Load and save it where the dialog opens.**

   | Dialog | Pass the saved value to `LoadCurrentSettings` | Save on OK and Apply | Live preview while open |
   |---|---|---|---|
   | Annotation Preferences | `AnnotationMenu.cs`, the menu handler that builds the view model | `SaveSettingsFromViewModel` | `ApplyLiveSettings` |
   | Viewer Preferences | `SectionViewerControl.menuViewerPreferences_Click` | `SaveViewerPreferencesFromViewModel` | `ApplyTextureLoadingSettings` or `ApplySectionNumberOverlaySettings` |

   A live preview must also undo itself: Cancel and Reset raise `PropertyChanged` with an empty name, and the preview
   handlers treat that as "every property".

6. **Write the setting's own tests and run the guards.** Pin the default, Cancel, Reset and any clamping in a test
   like `AnnotationPreferencesBarrelButtonTests` ([Write a Viking client unit test](https://github.com/jamesra/Viking/blob/dev/guides/how-to/write-a-viking-client-unit-test.md)).
   Then run the guard tests; what each enforces and its failure messages are in
   [Viking repository checks in the client tests](https://github.com/jamesra/Viking/blob/dev/guides/reference/viking-repository-checks-in-the-client-tests.md) (sections on viewer and annotation preferences):

   % check: skip needs a Viking Net4.8 checkout and Windows
   ```powershell
   dotnet test Clients/Viking/VikingCoreTests/VikingCoreTests.csproj --filter "FullyQualifiedName~ViewerPreferences"
   dotnet test Clients/Viking/WebAnnotationTests/WebAnnotationTests.csproj --filter "FullyQualifiedName~AnnotationPreferences"
   ```

7. **Tell users.** Add a bullet to `VikingChangelog.md` ([The Viking user changelog](../reference/the-viking-user-changelog.md))
   and a row to [Viewer and Annotation Preferences](https://connectomes.pitt.edu/reference/viewer-and-annotation-preferences.html) with the
   default, the range and what it changes.

## Changing an existing default

The `DefaultSettingValue` attribute is the value of every user who never saved that setting, so changing it changes
their Viking at the next update. Ask the Viking maintainer before changing one. Change the attribute, the `Default...` constant or
`ResetToDefaults` line, and (overlay and PID settings) `app.config` and
`Settings.settings` in one commit.

Users who saved the old default keep it. To move them too, migrate the stored value once on start, as
`ResolveAutoPolygonizeMinRadiusNanometers` in `Settings.Segmentation.cs` does for the old 75 nm auto-segment
radius; don't keep code that reads both old and new values.

## A per-volume hotkey or action

Hotkeys and create-structure actions are not preferences. Each volume names its `UserSettings.xml` in the VikingXML
(the `Uri` of `<DefaultWebAnnotationUserSettings>`); Viking downloads it into the volume cache, and the server's
copy can differ from the repository copy `Clients/Viking/WebAnnotation/UserSettings.xml`.

1. To add an element, attribute or enumeration value, change `WebAnnotationUserSettings.xsd` and add the same names
   to the generated class `webannotationusersettings.cs`, in one commit
   ("Regenerating the class" in [Viking repository checks in the client tests](https://github.com/jamesra/Viking/blob/dev/guides/reference/viking-repository-checks-in-the-client-tests.md)).
2. Use the new names in the repository `UserSettings.xml`; it must still validate.
3. Run the hotkey and schema checks
   ("When you add or change an annotation hotkey" in [Viking repository checks in the client tests](https://github.com/jamesra/Viking/blob/dev/guides/reference/viking-repository-checks-in-the-client-tests.md)).
4. Ask the volume's operator to update the server copy, or the change reaches no one.

## Troubleshooting

| Symptom | Cause | Fix |
|---|---|---|
| A new install shows one value; **Reset to Defaults** gives another. | The `Default...` constant or the `ResetToDefaults` line differs from `DefaultSettingValue`. | Make them equal; the guard tests name the setting. |
| The guard test passes but never looked at your setting. | The view model property is named differently from the setting (annotation), or the reset uses a literal instead of a `Default<setting name>` constant (viewer). | Rename to match. |
| `Setting not compared: <name>` | A property named in `RequiredMatches` was renamed or removed. | Restore the name match. |
| `No user setting for: <constant>` | A `Default...` constant on `ViewerPreferencesDialogViewModel` names no setting. | Name it `Default<setting name>` or add the setting. |
| `app.config <setting>`, `Settings.settings <setting>` or `Settings.Designer.cs <setting>` | An overlay or PID default differs in the file named. | Set the same value there. |
| The value is lost after Cancel, or the preview stays after Cancel. | `RevertToOriginal` or the preview handler skips the property. | Add it to both (steps 3 and 5). |
| The value is lost after OK. | `SaveSettingsFromViewModel` or `SaveViewerPreferencesFromViewModel` does not copy it, or the `Global` setter does not call `Save()`. | Add the line (steps 2 and 5). |

## Related pages

- [Viewer and Annotation Preferences](https://connectomes.pitt.edu/reference/viewer-and-annotation-preferences.html): every preference as users
  see it.
- [Viking repository checks in the client tests](https://github.com/jamesra/Viking/blob/dev/guides/reference/viking-repository-checks-in-the-client-tests.md).
- [Add a key, mouse gesture or help entry to a Viking command](add-a-key-or-help-entry-to-a-viking-command.md).
