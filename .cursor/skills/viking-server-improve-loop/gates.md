# Gates: Viking server deltas

Read by the implementer and the reviewer, after [core/gates-core.md](core/gates-core.md), which holds the gates every
loop shares (acceptance list, bug fixes, math and precision, test coverage, baselines, executable doc checks, mutation
check, benchmarks, commit). This file adds what is specific to this loop; where the two disagree, this file wins.
Protected areas are in [protected.md](protected.md).

## Acceptance, for C#

- **Semantics traps.** Records gain value equality (check dictionary keys, `HashSet`, `==`, reference identity). A
  class becoming a struct changes copy and null behavior. `in` on a non-readonly struct adds defensive copies. LINQ is
  lazy where a loop was eager. Async changes timing and thread. `var` or style changes alone are cosmetic.
- **Builds everywhere it is used.** Shared-library edits build Viking (.NET Framework 4.8), MonogameTestbed
  and Hamr (.NET 9). Server and gRPC-client edits build every solution that references the project (`gRPC.sln`,
  `Servers/GrpcAnnotationService.sln`, `Clients/Viking.sln`), for every target framework each project declares (a
  net48 target catches APIs only modern .NET has, such as `MinBy` or index-from-end). `Span<T>` and `ArrayPool<T>` on
  .NET 4.8 need `System.Memory`/`System.Buffers`; do not add a package only to save a few allocations.
- **Documentation.** [docs.md](docs.md) with [core/docs-standard.md](core/docs-standard.md).

## Bug fixes

- **User-visible record (core step 4).** For a bug a Viking user could notice (gRPC client track, or a server answer
  the client shows), add one line to `VikingChangelog.md` in the same commit, per `.cursor/rules/user-changelog.mdc`;
  a fix that reaches users only through a deploy or publish goes in a developer comment there instead.
- **Sibling sweep (core step 6)** covers every track's paths and the shared libraries. If the defect is also in code
  the WCF client has, record it in `mirrorPending` (SKILL.md Mirror to the WCF client).

## Math and precision, for this code

Volume coordinates reach the hundreds of thousands of pixels, section numbers run into the thousands, and
measurements are later converted to physical units (pixels to nm or µm). `float` holding volume-space coordinates,
accumulated transforms or long sums is under-precise; use `double` for geometry and measurement. Rendering may keep
`float` for MonoGame and GPU vertex data: subtract a nearby origin in `double` before converting. Watch implicit
narrowing through `Vector2`/`Vector3` and mixed `float`/`double` arithmetic.

## Tools

- **Property tests:** FsCheck (already referenced by `MonogameTestbed`, `GeometryTests`, `MorphologyMeshTest`; add the
  package to another test project when it needs one). Keep custom generators for domain types (polygons, transforms,
  section ranges) in the test project for reuse; generators or checks an application also uses go in
  `GeometryTestSupport` (decision 0007), never a ProjectReference from an application to a test project.
- **Closed sets:** `GrpcChannelDefaultsTests.RetryPolicy_CoversEveryReadRpcAndNoMutation` is the model; enumerate RPCs
  from the generated descriptors, enums with `Enum.GetValues`.
- **Mutation:** Stryker.NET (`dotnet stryker`, a global tool) from the covering test project, `--mutate` scoped to the
  changed production file.
- **Benchmarks:** BenchmarkDotNet in `Benchmarks/` (paired WCF/gRPC benchmarks: [parity.md](parity.md)). Create the
  project on first need and add it to the solutions that own the projects under test. Release builds,
  `[MemoryDiagnoser]`, the old code as the baseline method, setup in `[GlobalSetup]`, `--statisticalTest 5%`; a 5-10%
  result is re-run with `--iterationCount 30`. If `[IterationSetup]` is unavoidable, each invocation runs at least
  100 ms. Realistic inputs: test resources, `MorphologyMeshTest/DifficultCases`, captured annotation data, thousands of
  locations.
- **Architecture rules:** `Viking.ArchitectureTests` (project-reference rules read from the `.csproj` files;
  NetArchTest namespace rules are not added yet), see [scope.md](scope.md) Architecture.
- **Doc checks:** see [docs.md](docs.md) Doc checks.

## Baselines

- **Builds:** every solution in [scope.md](scope.md) and every shared library they reference, every target framework.
- **Tests:** every test project in scope. `AnnotationDatabaseTest` needs the SSDT targets; record it as not runnable
  when they are missing rather than as a failure.

## Server, SQL, and gRPC-client changes

- **Throwaway data only.** Tests and benchmarks run against the local `viking-annotation-sql` container (profile
  `local-sql`, database `AnnotationTest`, rebuilt from `CreateUpdateDatabase.sql` with seed rows on every start). Start
  it with `Start-AnnotationTestStack.ps1`; never point at a real annotation database. Stop what the wake started.
  Never rename its compose project or start it on a new network: its subnet is pinned (`deploy-hosts` rule), and an
  unpinned network took the live Identity down on 2026-12-07.
- **SQL changes.** Every schema or procedure change is a new DBVersion step at the end of
  `Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql`, written as `.cursor/rules/annotation-schema-changes.mdc`
  says (read it first); nothing else reaches deployed databases. In the same commit, mirror the change into the
  `.sqlproj` files (`dbo`, `graph`, `Storage`), `minimal-schema.sql` when the smoke schema holds the object, and the EF
  model, so tests see it. A change only in a copy is not a SQL fix. Prove the step runs once on a database built by the
  script, then is skipped on a second run. Prove a performance change with the query plan and
  `SET STATISTICS IO, TIME` before and after on realistic row counts, plus a result-equality test between old and new
  queries. Cover behavior with `AnnotationDatabaseTest`. A change that could alter existing rows, drop an object
  deployed databases use, or need a migration is a proposal.
- **Batch and boundary inputs (core Test coverage 5).** Queries that expand a list into SQL parameters stay under SQL
  Server's 2,100-parameter limit, counting every list in the query. Lists passed as table-valued parameters with a key
  (`integer_list`) are de-duplicated first.
- **Service changes.** Each changed RPC has a test through the gRPC test host. Compatibility: an existing client must
  still work; error status codes, ordering, and empty-result behavior do not change unless a parity row requires it
  (then record it in `PARITY.md`).
- **gRPC-client changes.** Run the gRPC test project and the parity tests; a change to a benchmarked row needs the
  paired benchmark ([parity.md](parity.md)).
- **Deploy changes.** See [deploy.md](deploy.md).

## Commit

Trailer `Improvement-Loop: <category>` (a number, or `A1`-`A4` for the Architecture track); the commit goes to the
repo of the wake's track.

## Publish

Count only commits this loop creates, per program. Nothing on this loop's tracks has a test feed: on the 6th commit for
a program (gRPC client, a server, SQL), tell the user once and reset that count. Server and SQL commits are never
deployed by the loop; the user deploys them with the script in [deploy.md](deploy.md). The Viking client is published
to Viking Test only by `viking-client-improve-loop` in `d:\src\git\Viking-Net4.8`.
