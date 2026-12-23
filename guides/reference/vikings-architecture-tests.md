# Viking's architecture tests

The rules every project in the Viking `dev` branch must keep about which projects it may reference, what each rule
checks, and how a rule may change.

The rules keep the layers apart: servers deploy without the desktop clients, the gRPC client and the servers share
only the `gRPC_Protos` contracts, and the shared libraries that place annotations in the tissue (`Geometry`,
`VolumeModel` and others) carry no application or test code with them. A broken layer does not show as a wrong
annotation, but it lets code that should be in one place drift into two copies.

## Where they are and how to run them

| What | Where |
|---|---|
| Project | `ArchitectureTests/Viking.ArchitectureTests.csproj` (MSTest, `net10.0`) |
| Solution | `gRPC.sln` and `Everything.sln`; not in `Clients/Viking.sln` or `Servers/GrpcAnnotationService.sln` |
| Branch | `dev` only; `Net4.8` has no architecture tests |
| Reads | every `.csproj` under the folder that holds `gRPC.sln`, at test time, so it needs the source tree |

From the root of a `dev` checkout ([Build and test the tools from source](../how-to/build-and-test-from-source.md)):

% check: skip needs a Viking dev checkout and the .NET 10 SDK
```powershell
dotnet test ArchitectureTests/Viking.ArchitectureTests.csproj
```

Run it after you add, move or delete a project, or change a `ProjectReference` or `Protobuf` item. It takes a few
seconds.

## What the graph holds

`ProjectGraph.cs` reads each `.csproj` and its `ProjectReference` items. Paths are relative to the repository root,
with forward slashes.

**Left out of the graph:** `bin`, `obj`, `.git`, `.vs` and `node_modules` folders; root folders whose name starts
with `tmp_`; WPF temporary projects (`*_wpftmp.csproj`); and the external folders `gRPC_Protos/`, `Servers/Libs/`
and `Servers/docs/` (submodules and vendored libraries).

**Project kinds.** Names are never used: `MonogameTestbed` is an application.

| Kind | How it is recognised |
|---|---|
| Test | `IsTestProject` is `true`, or a `TestProjectType` property, or the `MSTest.Sdk` project SDK, or a package or assembly reference to a test framework: `Microsoft.NET.Test.Sdk`, `MSTest`, `MSTest.TestFramework`, `MSTest.TestAdapter`, `xunit`, `xunit.core`, `xunit.v3`, `xunit.runner.visualstudio`, `NUnit`, `NUnit3TestAdapter`, `TUnit`, `Microsoft.VisualStudio.QualityTools.UnitTestFramework` |
| Executable | `OutputType` is `Exe` or `WinExe` |
| Web host | The project SDK starts with `Microsoft.NET.Sdk.Web` |
| Library | None of the above |

Packages that only extend a test framework (`xunit.extensibility.core`, `xunit.assert`) and FsCheck do not make a
project a test project, so a helper library may use them. A library that references a real test framework becomes a
test project, and the rules then treat it as one: this is why `GeometryTestSupport` has no MSTest reference
(decision 0007).

## The rules

Each rule's failure message starts with the text in the last column, followed by `Violations:` and one line per
offending reference, in the form `<from> -> <to> (Include="<as written>")`.

| Test | Rule | Why | Failure message starts |
|---|---|---|---|
| `Servers_NeverReferenceClientApplications` | No project under `Servers/` references a project under `Clients/Viking/`, `Clients/Jotunn/` or `Clients/Bifrost/`, or any executable under `Clients/`. | Servers deploy without the desktop clients; code both need belongs in a shared library. | `A project under Servers/ references a client application` |
| `GrpcClient_NeverReferencesServerProjects` | No project under `Clients/WebAnnotationModel.gRPC/` references a project under `Servers/`. | The gRPC client talks to the servers only through the generated `gRPC_Protos` contracts. | `The gRPC client (Clients/WebAnnotationModel.gRPC) references a server project` |
| `Libraries_NeverReferenceApplicationsHostsOrTests` | A library references only libraries. | Shared libraries sit below applications, service hosts and tests. | `A library references an application, a service host or a test project` |
| `Foundation_LibrariesNeverDependOnClientsOrServers` | The geometry, utility, annotation-contract and visualization libraries (`Geometry.Core`, `Geometry`, `Utils`, `GeometrySqlTypeMapper`, `AnnotationInterfaces`, `AnnotationVizLib`, `AnnotationVizLibODataClient`) reach no project under `Clients/` or `Servers/`, directly or through other projects; each must also be in the graph. | Clients and servers both share these libraries; a reference chain into either layer drags a client or a service into every consumer, even where each direct reference looks harmless. | `A foundation library depends, directly or transitively, on a project under Clients/ or Servers/` |
| `ProductionProjects_NeverReferenceTestProjects` | Only a test project may reference a test project. | An application that references a test project ships test code and its framework. [Decision 0007](https://connectomes.pitt.edu/reference/viking/server/decisions/0007-production-projects-never-reference-test-projects.html). | `A project that is not a test references a test project` |
| `Projects_HaveNoReferenceCycles` | No two projects reference each other, directly or through others, and none references itself. | A cycle makes the projects one unit that cannot be built, tested or layered apart. | `Projects reference each other in a cycle` (each cycle listed as `a <-> b`) |
| `ProjectReferences_AllResolve` | Every `ProjectReference` points at a project in the graph, or at a file that exists in an external folder. | A dead reference breaks its project's build and hides the edge from every other rule. [Decision 0006](https://connectomes.pitt.edu/reference/viking/server/decisions/0006-every-project-reference-resolves.html). | `A ProjectReference points at a project that does not exist` |
| `GeneratedGrpcTypes_ComeOnlyFromGrpcProtos` | Every `Protobuf` item compiles a file under `gRPC_Protos/`, each `.proto` is compiled by one project only, and no `.proto` file exists outside `gRPC_Protos/`. | One `.proto` compiled into two assemblies gives two incompatible copies of every message type. | `Generated gRPC types come from somewhere other than one project compiling gRPC_Protos` |

**Guard tests.** These check the checker, so that no rule passes because it sees nothing:

| Test | Guards against |
|---|---|
| `Graph_IsReadFromTheRepo` | A wrong root or an empty graph. It needs `Servers/GrpcAnnotationService/GrpcAnnotationService.csproj` in the graph and more than 100 projects and 300 references. |
| `Projects_AreClassifiedByKind` | A project kind no longer recognised. It pins the kind of a few known projects, including `GeometryTestSupport` as a library. |
| `FoundationDependencyViolations_FlagTransitiveReachAndMissingLibraries` | The foundation rule passing because the repository has no violation to show: it builds a small graph in which one library reaches a client project through a middle project, and one is missing. |
| `IsTest_RecognisesEveryTestFrameworkPackage` | A test framework the classifier misses. |
| `UnresolvedReferences_FlagsMissingProjectsAndMissingExternalFiles` | `ProjectReferences_AllResolve` passing because the repository happens to have no dead reference. |
| `IsExternal_OnlyTheExternalFolders` | The external folder list growing (for example matching `Servers/LibsOther/`). |

## When a rule fails

1. Read the violation lines: each names the referencing `.csproj` and the target.
2. Fix the code. Move what both projects need into a library they can both reference, invert the dependency, or
   remove the reference. Decision 0007 is a worked example: the FsCheck helpers that `MonogameTestbed` used moved out of
   `GeometryTests` into the new library `GeometryTestSupport`.
3. If the code cannot reasonably be fixed, the rule changes only through a decision; it is never silenced in the test.

## Changing a rule or adding an exemption

No rule has an exemption today. An exemption, a new rule that does not hold yet, or a dropped rule each needs a
decision record:

1. List the violations the rule finds now.
2. Write the options, usually: (a) fix the violations and keep the rule, (b) keep the rule with the violations
   exempted by name, (c) drop the rule. Ask the maintainer to choose.
3. Write the answer as a decision record in `Documentation/source/decisions/`
   ([Write a decision record](../how-to/write-a-decision-record.md)). Records 0006 and 0007 are the pattern; both
   chose (a).
4. If the choice is (b), exempt each reference by its exact `From` and `To` paths inside that rule's test, never by
   folder or pattern, and put the record's path in a comment next to the exemption, as the rules already cite theirs:

   % check: skip fragment of a C# test, not a runnable example
   ```text
   // Decision record: Documentation/source/decisions/NNNN-<slug>.md.
   ```

5. Commit the record and the test change together.

A new rule is added only when it holds on the current graph. Give it a one-line `// Reason:` comment in its test, as
the existing rules have.

## Not covered

The tests read project files only. Nothing checks namespaces inside the built assemblies, so a type that reaches
across layers through a reference the rules allow is not caught.

## Related pages

- [Architecture: context and containers](https://connectomes.pitt.edu/explanation/architecture/index.html): the systems these layers belong to.
- [Shared C# libraries across `dev` and `Net4.8`](../explanation/shared-csharp-libraries-across-dev-and-net48.md):
  the libraries these rules keep free of application code.
- [Viking decision records](https://connectomes.pitt.edu/reference/viking/server/decisions/index.html): every record, including 0006 and 0007.
