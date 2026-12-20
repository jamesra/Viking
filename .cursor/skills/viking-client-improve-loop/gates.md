# Gates: the client loop's deltas

Read by the implementer and the reviewer, together with [core/gates-core.md](core/gates-core.md), which holds the
shared gates (acceptance list, bug fixes, math, test coverage, baselines, executable doc checks, mutation,
benchmarks, commit, decisions). This file names the client's tools, builds, traps and publish rules; where it
disagrees with the core, it wins. Protected areas are in [protected.md](protected.md).

## Builds

- Shared-library edits build Viking (.NET Framework 4.8) and MonogameTestbed (.NET 9), for every target framework each
  project declares (a net48 target catches APIs that only modern .NET has, such as `MinBy` or index-from-end).
- Baseline builds: every solution holding a Client-track project (`Clients/Viking.sln`, `Everything.sln`,
  `Clients/Viewer.sln`) and every shared library they reference.
- Warnings count per project; nullable and XML doc warnings count.
- `Span<T>` and `ArrayPool<T>` on .NET 4.8 need `System.Memory`/`System.Buffers`; do not add a package only to save a
  few allocations.

## C# semantics traps

Records gain value equality (check dictionary keys, `HashSet`, `==`, reference identity). A class becoming a struct
changes copy and null behavior. `in` on a non-readonly struct adds defensive copies. LINQ is lazy where a loop was
eager. Async changes timing and thread. On .NET 4.8, records and `init` need an internal `IsExternalInit` shim
(copy `Clients/Viking/NGVV/IsExternalInit.cs`).

## Bug fixes: client specifics

- Typical real-use shapes: null data from the server, empty collections, missing sections or tiles, `NaN` transforms;
  off-by-one in section or index math; undisposed graphics resources, GDI objects or streams, and event subscriptions
  never removed; `async void` outside event handlers and `.Result`/`.Wait()` on the UI thread.
- A bug a Viking user could notice gets one line in `VikingChangelog.md` in the same commit (the repo's
  `user-changelog` rule), so the next Viking Test announcement lists it.
- The sibling sweep covers this repo's Client-track paths and every shared library they compile. Do not search or
  edit `d:\src\git\Viking`; the server loop owns it.

## Math and precision: client magnitudes

Volume coordinates reach the hundreds of thousands of pixels, section numbers run into the thousands, and
measurements are later converted to physical units (pixels to nm or µm). Coordinate spaces: mosaic, section, volume,
screen.

- **Under-precise:** `float` for volume-space coordinates, accumulated transforms or long sums. Use `double` for
  geometry and measurement. Rendering may keep `float` for MonoGame vertex data; subtract a nearby origin (camera or
  section offset) in `double` before converting.
- **Overly precise:** `double` or `decimal` for pixel intensities, colors, tile indices or GPU-bound vertices. Narrow
  only with a benchmark and a test that results stay within the data's resolution, and only if neighbours in the
  pathway would not cast back up.
- **Round trips** include implicit narrowing through `Vector2`/`Vector3` and mixed `float`/`double` arithmetic. Count
  the conversions a precision change adds or removes along the whole pathway.

## Test coverage: client tools and examples

- **Property tests: FsCheck**, already referenced by `MonogameTestbed`, `GeometryTests` and `MorphologyMeshTest`; add
  it to another test project when needed. Keep domain generators (polygons, transforms, section ranges) in the test
  project. For `float` code compare against `double`; for `double` code against `decimal` or exact rationals where it
  helps.
- **Closed sets** here: annotation and location types, command and action types, hotkey actions, pen and
  barrel-button kinds, store event kinds. `BarrelButtonBindingTests.FormatThenParse_RoundTrips` shows the enumeration.
- **Batch and boundary** APIs here: store `Add`, `GetObjectsByIDs` and `Save`, `ReviewChangeFeed.ApplyDeletes`,
  polygon, polyline and curve-fitting constructors over point lists, section range parsing. "Largest real size" is a
  full section's locations or a contour with thousands of vertices.
- A test-only wake (category 14) picks hotspots and shared libraries first; it counts toward the six-commit publish
  only if it would have caught a real defect.

## Architecture: client tools

- **Extractor:** `ProjectReference`s in the `.csproj` files of `Clients/Viking.sln` and the shared libraries they
  reference, plus cross-project `using`s. Graph in `.loop/architecture-graph.json` beside the ledger.
- **Rule check:** `Clients/VikingArchitectureTests`, NetArchTest, built for `net48` and run with the other tests.
  Starting layers (codify only what holds now; see [categories.md](categories.md) Architecture):
  Geometry/Geometry.Core and VolumeModel below WebAnnotationModel, below the viewer (NGVV, WebAnnotation),
  below `Viking.exe`; no library references `Viking.exe` or a test project; Geometry and VolumeModel reference no UI or
  MonoGame assembly.
- **Pages:** `Documentation/source/Client/architecture.rst` is the C4 component page for this repo's client projects
  (the layers above), with a figure from a Graphviz or Mermaid source kept next to it. The context and container page
  is on the umbrella site (connectomes-docs); check there only the containers this repo builds (the WCF Viking client,
  the WCF annotation server). Until each matches the graph, it is a standing A2 candidate.

## Executable doc checks: client commands

- Sphinx docs: `Documentation/make.bat html` with no new warnings when an `.rst` changed; `make.bat linkcheck` on the
  changed pages.
- A hotkey, menu path or setting named in a doc is resolved in its `KeyBinding` table, menu code or settings class (a
  check that can run repeatedly is better as a test).
- Commands that need a live annotation server run only against a test server or are marked as not checked by the loop.

## Mutation and benchmarks: client tools

- **Mutation:** Stryker.NET (`dotnet stryker`, a global tool) from the covering test project with `--mutate` on the
  changed file. It often cannot analyse these projects; mutate by hand then (core Mutation check).
- **Benchmarks:** BenchmarkDotNet in `Clients/VikingBenchmarks` (create on first need: a console project
  multi-targeting `net48` and `net9.0`, added to the solutions that own the code under test). Release builds,
  `[MemoryDiagnoser]`, old code as the baseline method, setup in `[GlobalSetup]`, no hand-written loops in benchmark
  bodies; `[IterationSetup]` invocations run at least 100 ms. Run with `--statisticalTest 5%`; re-run a 5-10% result
  with `--iterationCount 30`. Runtime: `net48` for Viking code, `net9.0` for MonogameTestbed-only code, both for
  shared code. Realistic inputs: test resources, `MorphologyMeshTest/DifficultCases`, captured annotation or volume
  data, real sizes.

## Commit

Trailers: `Improvement-Loop: <category>` (via `git commit --trailer`), plus the `Co-Authored-By` and
`Claude-Session` lines the session requires.

## Publish

Count only commits this loop creates, per program.

- **Viking:** on the 6th commit, load and follow the `deploy-viking-test` skill, then set the Viking count to 0.
  Publish finishes before the next sleep is armed. The announce goes to `#betatest` as `[Viking-Client]`, posted with
  the `vikingai` bot token in `d:\src\git\VikingSlackUsersAI\.cursor\mcp.json` (not the claude.ai Slack connector,
  which posts as the user).
- **Weekends and University of Pittsburgh holidays** (New Year's Day, Martin Luther King's Birthday, Spring Holiday,
  Memorial Day, Juneteenth, Independence Day, Labor Day, Thanksgiving, the day after Thanksgiving, the day before
  Christmas, Christmas Day; not Columbus Day): at most one Viking release per calendar day (America/Los_Angeles). If
  one already went out that day, keep counting and hold the publish until the next day, even past the 6th commit.
  The release at the end of a loop is exempt (James, 2026-12-19): when the `final` report is written and a publish is
  held, publish it then, even on a day that already had one.
- **Other programs (MonogameTestbed):** no test-feed skill exists. On the 6th commit, tell the user once and reset that
  count.
