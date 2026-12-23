# Preview a WPF dialog or help control without starting Viking

Render a control, dialog or help window from `Clients/Viking.UI.WPF` to a PNG, to check a layout change by eye or
send someone a picture, without opening a volume.

Starting Viking to look at one dialog means signing in, opening a volume and finding the command that shows it. The
offscreen render loads the built assembly into Windows PowerShell, builds the control, lays it out at a width you
choose and saves it. Agents use the same method (the `wpf-offscreen-preview` skill in Viking `Net4.8`,
`.cursor/skills/wpf-offscreen-preview/SKILL.md`).

![Viking's help window for the Measure command, rendered offscreen. Under "Active command: Measure", four rows: Shift keycap, hold to measure a horizontal line; Ctrl keycap, hold to measure a vertical line; mouse icon "click", start measuring from this point; mouse icon "right click", finish measuring. Under "Always active", the default command keys.](https://connectomes.pitt.edu/_static/figures/viking-help/measure-help-window.png)

The help window for `MeasureCommand`, rendered by this site's help-window preview script (step 2) with no volume open.

## Before you start

- Windows, a Viking `Net4.8` checkout, and the .NET SDK.
- Use **Windows PowerShell** (`powershell.exe`) with `-STA`: the assemblies target .NET Framework 4.8, and WPF needs
  a single-threaded apartment. (`pwsh` 7 also rendered the help window on 2026-12-06, but the skill and the media
  script use `powershell.exe`.)
- Keep the script and its PNGs outside the repository (a temp folder), and delete them when the change is done.

## Steps

1. **Build the WPF project** from the checkout root:

   % check: skip needs a Viking Net4.8 checkout and Windows
   ```powershell
   dotnet build Clients/Viking.UI.WPF/Viking.UI.WPF.csproj -c Release
   ```

   The output is `Clients\Viking.UI.WPF\bin\Release\net48\`. Rebuild after every XAML or code change you want to see.

2. **Start from the help-window script.** Copy
   [the help-window preview script](https://github.com/jamesra/connectomes-docs/blob/main/media/scripts/viking_help_window_preview.ps1)
   to a temp folder and set `$bin` to your checkout's `bin\Release\net48` folder. It covers both help controls:

   % check: skip needs a Viking Net4.8 build and Windows
   ```powershell
   cd $env:TEMP\viking-preview
   powershell.exe -NoProfile -STA -File .\viking_help_window_preview.ps1 window
   powershell.exe -NoProfile -STA -File .\viking_help_window_preview.ps1 bar
   ```

   `window` renders the help window's content at 900 px wide to `preview-window.png`; `bar` renders the help bar at
   1200 px to `preview-bar.png`, both beside the script and at twice screen resolution. It prints the laid-out size,
   for example `900 x 328.52`.

3. **Put your own entries in.** Replace `$measure` with the `HelpEntry` list of the command you changed, built the
   same way the command builds it (`HelpEntry.For(...)`, `.In(HelpSection.AlwaysActive)`, `.InGroup(...)`,
   `.Indented()`; see
   [Add a key, mouse gesture or help entry to a Viking command](https://github.com/jamesra/Viking/blob/Net4.8/guides/how-to/add-a-key-or-help-entry-to-a-viking-command.md)).

4. **For a dialog, render its content.** A `Window` cannot be rendered without showing it, so detach its `Content`
   and render that inside a white `Border` at the window's size. For **Viewer Preferences**:

   % check: skip needs a Viking Net4.8 build and Windows
   ```powershell
   $w = [Viking.UI.WPF.Forms.ViewerPreferencesDialog]::new()
   $w.ViewModel.ResetToDefaultsCommand.Execute($null)   # show the defaults, not zeros
   $c = $w.Content
   $w.Content = $null
   $c.DataContext = $w.DataContext
   $border = [Windows.Controls.Border]::new()
   $border.Background = [Windows.Media.Brushes]::White
   $border.Child = $c
   $border.Measure([Windows.Size]::new($w.Width, $w.Height))
   $border.Arrange([Windows.Rect]::new([Windows.Size]::new($w.Width, $w.Height)))
   $border.UpdateLayout()
   ```

   Then render `$border` with `RenderTargetBitmap` and save it with `PngBitmapEncoder`, as the end of the help-window
   script does. A dialog's view model starts with the .NET defaults of its properties (0, false); set the values you
   want to see, or run its reset command as above.

5. **Look at the PNG**, at the widths that matter: the help bar and help window are resized by users, so render at a
   narrow and a wide width when you change wrapping.

## Troubleshooting

| What you see | Cause | Fix |
|---|---|---|
| `Unable to find type [Viking.UI.WPF.HelpWindow]` (or another Viking type) | `$bin` points at a folder without the build, or the project was not built in that configuration. | Build with `-c Release` (step 1) or point `$bin` at `bin\Debug\net48`. |
| `The calling thread must be STA, because many UI components require this.` | The script ran on a multi-threaded apartment (`-MTA`, or a runner that starts PowerShell that way). | Run it with `powershell.exe -NoProfile -STA -File ...`. |
| `Specified element is already the logical child of another element. Disconnect it first.` | The window's `Content` was put in the `Border` without detaching it. | Set `$w.Content = $null` before `$border.Child = $c`. |
| The PNG is black around the control | The control's background is transparent. | Keep the white `Border` around it. |
| Sliders and numbers show 0 | The view model holds .NET defaults. | Set its properties or run its reset command (step 4). |
| A one- or two-letter function in your script does something else | It shares a name with a PowerShell alias (`h` is `Get-History`). | Give functions longer names. |

## Related pages

- [Add a Viking user setting or preference end to end](https://github.com/jamesra/Viking/blob/Net4.8/guides/how-to/add-a-viking-user-setting-or-preference.md): the dialogs
  you are most likely to preview.
- [Write a Viking client unit test](write-a-viking-client-unit-test.md): to pin a layout rule once you have seen it.
