# Gates: the Hamr loop's deltas

Read with [core/gates-core.md](core/gates-core.md), which holds the shared gates. The C# traps, bug-fix shapes, math and
benchmark rules in the server loop's [gates.md](../viking-server-improve-loop/gates.md) apply; its server, SQL, parity and
deploy sections don't.

## Builds and tests

- Build `Clients/Hamr/Hamr/Hamr.csproj` with `-p:Platform=x64`, Debug and Release, and run `Clients/Hamr/HamrTests`.
- A change in shared code also builds `Clients/MonogameTestbed` and runs the tests of the changed library. For
  MorphologyMesh or Geometry that includes `MorphologyMeshTest` with the difficult cases.
- **Same mesh:** a change that is not meant to alter meshes exports RC1 structure 180 headless before and after
  (`Hamr.exe -s 180 -e RC1 --stos-group SliceToVolume1 -o <folder> -q`). The vertex and face counts and the failed-slice
  list must match.

## The window

- **Never on James's desktop.** He works on this machine, and a visible window takes his keys and scrolling. Run Hamr on
  its own hidden desktop (`CreateDesktop`, then `CreateProcess` with `lpDesktop`), capture it with `PrintWindow` from a
  helper on that desktop, and drive it with UI Automation or messages posted to that window.
  WPF paints there when a `DOTNET_STARTUP_HOOKS` dll sets `RenderOptions.ProcessRenderMode = SoftwareOnly`: see
  `media/scripts/hamr_window_shots.ps1` in connectomes-docs. Menus, the save dialog and the 3D view stay out of reach.
- Every change to what a user sees is checked in the running window, with a before and an after screenshot in
  `...\Automatic Improvement Reports\Hamr\screens\` (`<sha or date>_<stage>_<before|after>.png`). Capture only Hamr's own
  window. Screenshots show public volumes only and no user names.
- Nothing slow runs on the UI thread. The window still moves and Cancel or Close still works while a cell loads.
- Close every Hamr process the wake started, by its process id.

## Commit

Stage by path, on `dev`. Trailers: `Improvement-Loop: hamr-<track>` plus the session's own lines. Push when green. A
change a user can see updates `Documentation/source/Client/hamr.rst` in the same commit. Hamr has no change log of its
own; the Hamr Test announcement lists the commits since the last build.
