# Build and test the tools from source

Clone each code repository on the branch you commit to, build it and run its tests.

The code lives in four repositories, plus the shared `.proto` files and the deployment tooling. Work on the branch in the table: there are no
feature branches and no pull requests. Commit on that branch and push when the work is finished.

| Repository | Branch | Holds | Language |
|---|---|---|---|
| [Viking](https://github.com/jamesra/Viking) | `dev` | Servers (gRPC annotation, section correction, OData, export, Identity), Docker files, the gRPC clients (gRPC Viking, Jotunn, VikingAU) | C#, .NET 10 |
| [Viking](https://github.com/jamesra/Viking), checked out a second time | `Net4.8` | The Viking client people install (WCF), VikingAU, MonogameTestbed, and the WCF annotation server | C#, .NET Framework 4.8 |
| [viking_gRPC_protos](https://github.com/jamesra/viking_gRPC_protos) | `master` | Every `.proto` file; a submodule (`gRPC_Protos`) of both Viking checkouts and of Sam2Trainer | Protocol Buffers |
| [nornir](https://github.com/jamesra/nornir) | `dev` (the umbrella repository, which holds each package as a submodule pointer); each package submodule on the branch named in `.gitmodules` | Volume building, Pyre, the Docker stack tooling, training-set export | Python |
| [Sam2SegmentationTrainer](https://github.com/jamesra/Sam2SegmentationTrainer) (Sam2Trainer) | `master` | SAM2 fine-tuning, the segmentation server, the annotation galleries | Python |
| [connectomes-deploy](https://github.com/jamesra/connectomes-deploy) | `main` | `stack.ps1`, the host layout (`Initialize-DockerHost.ps1`), image pins; no application code | PowerShell |

Which change goes where: server and container work in Viking `dev`; client fixes first in `Net4.8`, then the same
edit in Viking `dev` `Clients/` where the code matches (see [Make a cross-repo change](make-a-cross-repo-change.md)).
Each repository's `CLAUDE.md` (or Nornir's `AGENTS.md`) indexes its coding rules; read it before your first edit.

## Viking servers and gRPC clients (`dev`)

Needs Windows and the .NET SDK named in `global.json` (10.0).

1. Clone with the submodules (`gRPC_Protos` and three NetTopologySuite libraries):

   ```powershell
   git clone --recurse-submodules -b dev https://github.com/jamesra/Viking.git Viking
   ```

2. Build what you changed. `Everything.sln` holds almost every project; `Servers/GrpcAnnotationService.sln` and
   `Clients/Viking.sln` are smaller:

   ```powershell
   dotnet build Viking/Servers/GrpcAnnotationService.sln
   ```

   The C# gRPC types are generated from `gRPC_Protos` at build time (`Grpc.Tools`); nothing generated is committed.

3. Run the test project next to the code you changed, for example:

   ```powershell
   dotnet test Viking/Servers/GrpcSectionCorrectionService.Tests/GrpcSectionCorrectionService.Tests.csproj
   ```

   Test projects end in `Tests` or `.Tests` (find them with `Get-ChildItem -Recurse -Filter *Tests.csproj`, and the
   same with `*.Tests.csproj`). Each project names its target framework, and several `dev` test projects target
   `net9.0`, `net8.0` or `net9.0-windows` rather than `net10.0`: install the matching runtime too, or `dotnet test`
   stops with `You must install or update .NET to run this application`. Tests that need a live database are in
   the `LiveData` category; leave them out with `--filter "TestCategory!=LiveData"`. Shared client code
   (`Clients/MonogameXNAGraphicsShared/` and others) must still build in both `Clients/Viking.sln` and
   `Everything.sln`.

4. The gRPC annotation integration tests create and delete annotations, so they need a throwaway SQL Server and
   Identity server in Docker. Start them with:

   ```powershell
   Viking/Servers/GrpcAnnotationService/scripts/Start-AnnotationTestStack.ps1 -Build
   ```

   The script builds the `AnnotationTest` database from the deploy script, refuses any other database, and saves
   the test certificates the tests pin. It never touches a real annotation database.

(viking-client-net48)=
## Viking client (`Net4.8`)

Needs Windows, the .NET 10 SDK (`global.json` asks for 10.0.100) and the .NET Framework 4.8 targeting pack.

1. Clone the `Net4.8` branch into its own folder, with its own `gRPC_Protos` checkout:

   ```powershell
   git clone -c core.longpaths=true --recurse-submodules -b Net4.8 https://github.com/jamesra/Viking.git Viking-Net4.8
   ```

2. Build the client. Close any `Viking.exe` you started from this checkout first; it locks the build output.

   ```powershell
   dotnet build Viking-Net4.8/Clients/Viking/Viking/Viking.csproj -c Release
   ```

3. Run the tests. The full list is in that checkout's `README.md`; the main ones:

   ```powershell
   dotnet test Viking-Net4.8/Clients/Viking/WebAnnotationTests/WebAnnotationTests.csproj
   dotnet test Viking-Net4.8/GeometryTests/GeometryTests.csproj
   ```

   To run every test project at once, `dotnet test Viking-Net4.8/Everything.sln` (it holds all but
   `LocalBookmarksTests`; the list per branch is in
   [Viking client test projects on each branch](../reference/viking-client-test-projects-on-each-branch.md)).
   Tests that call live services carry `[TestCategory("IntegrationTest")]` and are skipped by default; run them with
   `--filter TestCategory=IntegrationTest`.

User-visible changes go in `VikingChangelog.md` in the same commit; the site publishes it as the
[change log](https://connectomes.pitt.edu/reference/viking/client/changelog.html).

## Nornir (`dev`, with submodules)

Every `nornir-*` package (and `dm4`) is a git submodule of the umbrella repository.

1. Clone with the submodules, then put each submodule on its branch (a clone leaves them detached):

   ```bash
   git clone --recurse-submodules -b dev https://github.com/jamesra/nornir.git nornir
   cd nornir
   git submodule foreach 'git checkout "$(git config -f "$toplevel/.gitmodules" submodule.$name.branch)"'
   ```

2. Set up Python. On Windows with a display (for Pyre), make a virtual environment and install the packages
   editable, in the order in Nornir's [Pyre development](https://github.com/jamesra/nornir/blob/dev/docs/development/pyre_development.rst)
   page (the list includes `pytest` and `threadpoolctl`). Run it from the umbrella root, with the environment
   active.

   On Linux or in Docker, use the [Nornir programmer shell](https://github.com/jamesra/nornir/blob/dev/guides/how-to/nornir-programmer-shell.md), which installs everything
   for you.

3. Run the tests for the package you changed, from the umbrella root, with `NORNIR_HEADLESS=1`. In PowerShell:

   ```powershell
   $env:NORNIR_HEADLESS = '1'
   $env:TESTINPUTPATH = 'D:\nornir-testdata'
   $env:TESTOUTPUTPATH = 'D:\nornir-test-output'
   $env:NORNIR_IMPORT_CACHE_PATH = 'D:\nornir-test-output\ImportCache'
   python -m pytest nornir-buildmanager/tests/pipeline -m "not graphical and not slow and not gpu and not needs_data" -q
   ```

   `tests/pipeline` builds small volumes end to end and takes most of an hour on a CPU. While you work, name only
   the test files next to your change; run the whole folder before you push. That time is with the test data: if
   `TESTINPUTPATH` points at an empty folder, the volume-building tests skip with a `Test data for platform does not
   exist` message and the run ends in seconds. The corpus and the list of tests that need no data (the CI list) are
   on [Run the Nornir test suites](https://github.com/jamesra/nornir/blob/dev/guides/how-to/run-the-nornir-test-suites.md).

   In the programmer shell `NORNIR_HEADLESS` is already set:

   ```bash
   python -m pytest nornir-buildmanager/tests/pipeline -m "not graphical and not slow and not gpu and not needs_data" -q
   ```

   Tests that build volumes read the test data from `TESTINPUTPATH` and write to `TESTOUTPUTPATH` (never the
   checkout); without `TESTOUTPUTPATH` they fail. Without `NORNIR_IMPORT_CACHE_PATH`, imports write their parse
   caches (`*.pickle`) into the test data folders. The programmer shell sets all three. CI runs a fixed list from `.github/workflows/unit-tests.yml`; run that list too when you change
   `nornir-shared`, `nornir-pools` or `nornir-imageregistration`.

4. Commit inside the package, then the new pointer in the umbrella; push packages first:
   [Ship a Nornir change across submodules](https://github.com/jamesra/nornir/blob/dev/guides/how-to/ship-a-nornir-change-across-submodules.md).

Pipelines and their arguments are declared in `nornir-buildmanager/nornir_buildmanager/config/Pipelines.xml`;
Nornir's [pipelines reference](https://github.com/jamesra/nornir/blob/dev/docs/pipelines.rst) lists them. To add
one, or a step in one: [Write a Nornir pipeline stage](https://github.com/jamesra/nornir/blob/dev/guides/how-to/write-a-nornir-pipeline-stage.md).


## Sam2Trainer (`master`)

The trainer and the segmentation server need an NVIDIA GPU for training and serving; their unit tests do not.
Python outside the containers: the segmentation server installs on 3.11 or later, the trainer needs 3.13 or later
(its container has 3.13), and the gallery image runs 3.14.

1. Clone with the `gRPC_Protos` submodule:

   ```bash
   git clone --recurse-submodules -b master https://github.com/jamesra/Sam2SegmentationTrainer.git Sam2Trainer
   ```

2. Trainer tests: start the dev container as the repository's `README.md` describes (Build, then Run / Dev
   Container), then inside it:

   ```bash
   python -m unittest discover -s tests -t /workspace -v
   ```

   That container needs GPU passthrough and the lab's NAS credentials (the README's prerequisites). Without them,
   run steps 3 and 4, which need neither.

3. Segmentation server tests (no GPU; SAM2 is replaced by fakes). The suite also fails when the committed gRPC
   stubs no longer match the proto:

   ```bash
   cd Sam2Trainer/SegmentationServer
   pip install -e segmentation_grpc -e "segmentation_server[dev]"
   cd segmentation_server
   python -m pytest
   ```

   The install pulls SAM2 itself (the package `SAM-2`): the server imports it even though the tests replace it.

4. Gallery tests (no GPU, no container). In a virtual environment, install the gallery image's packages plus the
   test tools, then run the tests from the gallery folder:

   ```bash
   pip install "numpy>=2.2" pillow scipy grpcio protobuf contourpy pytest hypothesis
   cd Sam2Trainer/annotation-gallery
   python -m pytest tests
   ```

   The package list is the `pip install` line in `annotation-gallery/Dockerfile`. The mask-refresh import test also
   needs the Nornir checkout at `D:\src\git\nornir\nornir-buildmanager` and skips without it.

## Troubleshooting

| Message | Cause | Fix |
|---|---|---|
| `A compatible .NET SDK was not found` | The SDK in `global.json` is not installed (10.0 for both branches). | Install that SDK. |
| `CS0518 ... IsExternalInit` | `init` or `record` used in a `net48` or `netstandard2.0` project. | Use ordinary properties and classes in those projects; build every target framework. |
| A `net48` test run stops printing and never ends; a window `Assertion Failed: Abort=Quit, Retry=Debug, Ignore=Continue` is open | A `Debug.Assert` failed in a Debug build. On `net48` it opens a dialog and waits; on `net9.0` the same test fails instead. | Read the assert in the dialog and report it to the code's owner. **Ignore** lets the run go on; `-c Release` leaves the asserts out. |
| File locked during build (`MSB3027`, `MSB3021`) | A running `Viking.exe` holds the Debug output. | Close Viking and build again. |
| `+` in `git submodule status` | A Nornir or `gRPC_Protos` pointer differs from the recorded commit. | Commit the pointer in the parent repository (step 4 above), or `git submodule update --init` to go back. |
| `Filename too long` and `fatal: unable to checkout working tree` during the `Net4.8` clone | Some WCF client paths pass Windows' 260-character limit. | Clone with `-c core.longpaths=true` (step 1), or set `git config --global core.longpaths true`. |
| `.proto` not found in a C# build | `gRPC_Protos` was not cloned. | `git submodule update --init` in that checkout. |
