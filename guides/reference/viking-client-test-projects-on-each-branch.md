# Viking client test projects on each branch

The test projects for the Viking client and the libraries it ships, on the `Net4.8` branch (the WCF client
annotators install) and on `dev` (the gRPC client and Jotunn): target frameworks, test categories, how to run a
subset, and what each needs to run.

How to clone and build each branch: [Build and test the tools from source](../how-to/build-and-test-from-source.md).
The tests that read the source tree (help, hotkeys, preferences, changelog):
[Viking repository checks in the client tests](viking-repository-checks-in-the-client-tests.md).

## No CI

Neither branch has CI (no `.github/workflows`): a push runs no test
([From a commit to a running service](../explanation/from-a-commit-to-a-running-service.md)). Run the projects next to
your change before you push, on every target framework they build.

## The projects

Paths are from the repository root. "—" means the project is not on that branch. Every project uses MSTest unless
noted.

| Project | `Net4.8` targets | `dev` targets | What it covers |
|---|---|---|---|
| `Clients/CommonTests` | `net48` | `net48` | `Viking.Common`: help entries, HTTP caching, endpoints, credentials. |
| `Clients/VolumeModelTests` | `net48;net9.0` | `net48;net9.0` | Volumes, sections and transforms (`VolumeModel`). |
| `Clients/Viking.SectionCorrectionClient.Tests` | `net10.0` | `net10.0` | The section correction client. |
| `Clients/Viking/LocalBookmarksTests` | `net48` | `net48` | Bookmark files. |
| `Clients/Viking/VikingCoreTests` | `net48` | `net48;net10.0-windows` | The viewer (`VikingCore`, `Clients/Viking/NGVV`), the help window, preferences, the changelog. |
| `Clients/Viking/VikingTests` | `net9.0-windows` | `net9.0-windows` | Volume catalog, endpoints, texture cache. |
| `Clients/Viking/WebAnnotationTests` | `net48` | `net48;net10.0-windows` | The annotation overlay, commands and views (`WebAnnotation`). The largest project. |
| `Clients/WebAnnotationModelTest` | `net48` | — (`dev` keeps no WCF code) | The WCF annotation model against a live server (see below). |
| `Clients/WebAnnotationModel.gRPC.Tests` | — | `net8.0`, NUnit | The gRPC annotation stores. |
| `Clients/MonogameTestbedTests` | — | `net9.0-windows` | MonogameTestbed (in `Clients/Viewer.sln` only). |
| `Clients/Hamr/HamrTests` | — | `net10.0-windows` | Hamr, the meshing app (in `Clients/Viewer.sln` and `Everything.sln`). |
| `GeometryTests` | `net48;net9.0` | `net48;net9.0` | `Geometry`, shared by the client and the servers. Takes a minute or two per framework. |

The shared libraries the client ships also have test projects at the root: `AnnotationVizLibTests`, `GraphLibTest`,
`SIMeasurementTests`, `UnitsAndScaleTests`, `SqlGeometryUtilsTest`, `GeometryOGCMapperTest`.

A `net48` test needs the .NET Framework 4.8 targeting pack. Both branches' `global.json` ask for the .NET 10 SDK
(10.0.100).

### Which solution builds them

`dotnet test <solution>` runs only the test projects in that solution.

| Project | `Clients/Viking.sln` | `Everything.sln` |
|---|---|---|
| `CommonTests`, `VolumeModelTests`, `Viking.SectionCorrectionClient.Tests` | no | yes |
| `LocalBookmarksTests` | yes | `dev` only |
| `VikingCoreTests`, `VikingTests`, `WebAnnotationTests`, `GeometryTests` | yes | yes |
| `WebAnnotationModelTest` (`Net4.8`) | yes | yes |
| `WebAnnotationModel.gRPC.Tests` (`dev`) | no | yes |

## Categories

| Category | Branch | Where | Skipped by default? |
|---|---|---|---|
| `IntegrationTest` | `Net4.8` | `AnnotationVizLibTests` (live WCF and OData services), `WebAnnotationModelTest` | Yes: the project sets `VSTestTestCaseFilter` to `TestCategory!=IntegrationTest`. |
| `Slow` | both | `VikingCoreTests` `OCPVolumesTests.ServerNeverAnswers_ReturnsOneMessageAfterTimeout` (waits out a 100 s timeout) | No. |
| `GPU` | `dev` | `VikingCoreTests` `GraphicsDeviceSmokeTests` | No; inconclusive without a Direct3D adapter. |

`WebAnnotationModelTest` (`Net4.8`) calls a WCF annotation server hard-coded in the test. It is tagged
`IntegrationTest` and its project skips that category by default, like `AnnotationVizLibTests`.

## Running a subset

Run from the checkout root. Every command needs Windows.

| To | Add |
|---|---|
| Run one class | `--filter "FullyQualifiedName~KeyBindingTests"` |
| Run several | `--filter "FullyQualifiedName~HelpCoverageTests\|FullyQualifiedName~KeyBindingTests"` (`\|` is or, `&` is and) |
| Leave out the slow test | `--filter "TestCategory!=Slow"` |
| Run the integration tests (`Net4.8`) | `--filter TestCategory=IntegrationTest` (a filter you give replaces the project's default) |
| Run one framework of a multi-target project | `--framework net48` (or `net10.0-windows`, `net9.0`) |
| Test the last build without building | `--no-build` |
| Test a Release build | `-c Release` (with `--no-build`, the Release build must exist) |

For example, on `dev`, the changelog tests on .NET Framework only, from an existing Debug build:

% check: skip needs a Viking dev checkout and Windows
```powershell
dotnet test Clients/Viking/VikingCoreTests/VikingCoreTests.csproj --no-build --framework net48 --filter "FullyQualifiedName~ChangelogTests"
```

`--no-build` runs whatever is in `bin/<configuration>/<framework>`, which may be older than your source. Use it to
rerun tests quickly after one build, or while a running `Viking.exe` locks the client's Debug output and a build
would fail; build first after any source change.

## What a test needs to run

| Needs | Tests | Without it |
|---|---|---|
| A checkout above the test binaries | The [repository checks](viking-repository-checks-in-the-client-tests.md), `ChangelogTests`; on `Net4.8` also `FrameRequestsTests` (finds `Clients/Monographics/Content`) | Inconclusive, not failed. Run from a checkout, not from copied binaries. |
| A graphics device | `GraphicsDeviceSmokeTests` (`dev`) | Inconclusive. |
| A running Viking window | `DialogSmokeTests.FlaUI_RunningViking_HelpMenuContainsVersionInfo` (`dev`) | Inconclusive; it attaches, it never starts Viking. |
| A primed RC2 mosaic (`VIKINGBENCH_ROOT`, default `%LOCALAPPDATA%\VikingVolumeBench`) | `JsonTransformSerializerTests.Rc2MosaicRoundTripsExactly` | Inconclusive. |
| A 64-bit test host | Two `WinMsgInputWordTests` | Inconclusive on 32-bit. |

Tests in one assembly share statics such as the HTTP client and the texture cache; the `Net4.8` rule
`tests-shared-state.mdc` says how a test that replaces one restores it.

## Messages

| Message | Cause | Fix |
|---|---|---|
| `The test source file "...\bin\Debug\net10.0-windows\VikingCoreTests.dll" provided was not found.` | `--no-build` or `--framework` named a build that doesn't exist, for example `net10.0-windows` on `Net4.8`, where `VikingCoreTests` is `net48` only. | Build that configuration and framework, or name one the branch has (table above). |
| `No test matches the given testcase filter ...` | The filter matched nothing in that project, for example `TestCategory=GPU` on `Net4.8`. | Check the class or category is on this branch and in this project. |
| `A compatible .NET SDK was not found` | The SDK `global.json` asks for is missing. | See [Build and test the tools from source](../how-to/build-and-test-from-source.md). |
| `MSB3027` or `MSB3021` (file locked) | A running `Viking.exe` holds the Debug output. | Close Viking, or test the last build with `--no-build`. |

## Related pages

- [Viking's architecture tests](vikings-architecture-tests.md): the `dev` project-reference checks (`ArchitectureTests`,
  in `gRPC.sln` and `Everything.sln`).
- [Port a `Net4.8` client fix to `dev`](../how-to/port-a-net48-client-fix-to-dev.md): run the ported tests on every
  framework.
- [Add a key, mouse gesture or help entry to a Viking command](https://github.com/jamesra/Viking/blob/Net4.8/guides/how-to/add-a-key-or-help-entry-to-a-viking-command.md).
