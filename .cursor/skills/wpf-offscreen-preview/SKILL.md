---
name: wpf-offscreen-preview
description: Render a Viking WPF control or window (HelpBar, HelpWindow, help rows, icons in Viking.UI.WPF) to a PNG without starting Viking, to check a layout change by eye or send the user a picture. Use after changing XAML or code-built WPF layout in Clients/Viking.UI.WPF.
---

# Offscreen preview of a WPF control

Use this to check a WPF layout change in `Clients/Viking.UI.WPF` without running Viking: it gives a PNG you can view with
Read or send to the user.

1. Build the project: `dotnet build Clients/Viking.UI.WPF/Viking.UI.WPF.csproj -c Release`.
2. Write the script to the session scratchpad, not the repo, and run it with **Windows PowerShell in STA mode**:
   `powershell.exe -NoProfile -STA -File <scratchpad>\preview.ps1`. WPF needs STA, and the net48 assemblies need
   Windows PowerShell, not pwsh.
3. In the script:

```powershell
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
$bin = 'D:\src\git\Viking-Net4.8\Clients\Viking.UI.WPF\bin\Release\net48'
Get-ChildItem $bin -Filter *.dll | % { try { [Reflection.Assembly]::LoadFrom($_.FullName) | Out-Null } catch {} }

$c = [Viking.UI.WPF.HelpBar]::new()          # or HelpWindow, or a converter's output
# set properties / entries here, e.g. $c.Entries = ...
$c.Measure([Windows.Size]::new(900, [double]::PositiveInfinity))
$c.Arrange([Windows.Rect]::new($c.DesiredSize))
$c.UpdateLayout()

$bmp = [Windows.Media.Imaging.RenderTargetBitmap]::new([int]$c.ActualWidth, [int]$c.ActualHeight, 96, 96,
        [Windows.Media.PixelFormats]::Pbgra32)
$bmp.Render($c)
$enc = [Windows.Media.Imaging.PngBitmapEncoder]::new()
$enc.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
$f = [IO.File]::Create("$PSScriptRoot\preview.png"); $enc.Save($f); $f.Close()
```

Gotchas:
- Use `[Type]::new(...)`, not `New-Object T(a, b)`: the parenthesised form passes an array.
- Do not name script functions with one or two letters (`H`, `R`): they clash with built-in aliases such as `h` (Get-History).
- A transparent background renders black in some viewers; wrap the control in a `Border` with a `Background` to see it
  as Viking does.
- A Window cannot be rendered unshown; render its `Content` instead.
- Delete the script and PNGs when the change is done.
