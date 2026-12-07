# Scope: tracks, repos, and builds

Read by the scout and the implementer. Protected areas are in [protected.md](protected.md).

## Tracks

Each wake works one track. The scout rotates tracks as well as categories (see [categories.md](categories.md)) and prefers `STEERING.md` `focus:`.

| Track | Repo / branch | Paths | Build and test |
|-------|---------------|-------|----------------|
| **gRPC client** | `d:\src\git\Viking` / `dev` | `Clients/WebAnnotationModel.gRPC`, `Clients/WebAnnotationModel.gRPC.Tests`, client-side consumers of `gRPC_Protos` | `Clients/Viking.sln` and the gRPC test project |
| **Server** | `d:\src\git\Viking` / `dev` | `Servers/GrpcAnnotationService`, `Servers/GrpcSectionCorrectionService`, `Servers/DataExport`, `Servers/ConnectomeDataModelCore`, their tests and Dockerfiles | `gRPC.sln`, `Servers/GrpcAnnotationService.sln`, covering test projects |
| **SQL** | `d:\src\git\Viking` / `dev` | `Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql` (the only path to deployed databases: every schema change is a new DBVersion step there, per `.cursor/rules/annotation-schema-changes.mdc`), mirrored into `Servers/AnnotationDatabase` (`dbo`, `graph`, `Storage`, `scripts`, `AnnotationDatabaseTest`); the rest of `Servers/SQL` is read-only reference | `AnnotationDatabaseTest` against the throwaway SQL container; `.sqlproj` build |
| **Parity** | `d:\src\git\Viking` / `dev`; `d:\src\git\Viking-Net4.8` / `Net4.8` read-only | the matrix and benchmarks in [parity.md](parity.md) | paired benchmarks |
| **Deploy** | `d:\src\git\Viking` / `dev` | `Servers/GrpcAnnotationService/scripts`, `docker-compose*.yml`, config templates; see [deploy.md](deploy.md) | `-WhatIf` run, `Scripts/ValidateDockerSetup.ps1` |
| **Docs** | `d:\src\git\Viking` / `dev` | see [docs.md](docs.md) | documented commands actually run; Sphinx build and linkcheck |
| **Architecture** | `d:\src\git\Viking` / `dev` | the dependency graph of every project in the solutions above; `ArchitectureTests/`; `Documentation/source/server/architecture.rst`; see Architecture below and [core/architecture.md](core/architecture.md) | `ArchitectureTests/Viking.ArchitectureTests.csproj` |

## Architecture

The Architecture track follows [core/architecture.md](core/architecture.md). For Viking:

- **Graph.** Nodes are the projects of `gRPC.sln`, `Servers/GrpcAnnotationService.sln` and `Clients/Viking.sln`
  (plus `Servers/IdentityServer/**`); edges are `ProjectReference`s, read from the `.csproj` files with the referencing
  file, plus namespace dependencies between the repo's assemblies (NetArchTest). Write it to
  `.loop/architecture-graph.json`.
- **Rules.** `ArchitectureTests/Viking.ArchitectureTests.csproj` (net10.0, MSTest, in `gRPC.sln` and `Everything.sln`; created in
  f3253f32). Project-reference rules read the `.csproj` files; `Projects_AreClassifiedByKind` pins how projects are
  classified, so a rule cannot pass vacuously. Namespace rules (NetArchTest.Rules on the built assemblies) are not
  added yet; adding the package and the first namespace rule is an A3 candidate. Rules to test against the current graph
  first (codify only those that hold; a failing one is a decision):
  - servers (`Servers/**`) never reference client applications (`Clients/Viking`, `Clients/Jotunn`, viewers);
  - the gRPC client (`Clients/WebAnnotationModel.gRPC`) never references a server project;
  - shared libraries (`Geometry`, `AnnotationVizLib`, `VolumeModel`, `ConnectomeDataModelCore`, ...) never reference an
    application, a service host or a test project;
  - no production project references a test project;
  - no cycles between projects;
  - generated gRPC types come only from `gRPC_Protos` (no second copy of a `.proto` message in another assembly).
- **Pages.** The C4 context and container page is on the umbrella site (connectomes-docs, see
  [core/docs-standard.md](core/docs-standard.md) Where pages go): Viking clients, the gRPC and WCF annotation
  services, section correction, Identity, segmentation (Sam2Trainer), OData and export (IIS), the annotation
  databases and the tile servers. `Documentation/source/server/architecture.rst` becomes the component page for this
  repo's projects. Figures are Mermaid or Graphviz sources kept next to each page (the old `Architecture.png` is
  replaced). Until both match the graph, each is a standing A2 candidate.
- **Wire contracts.** A rule fix that moves a type across assemblies used by released clients, or touches a `.proto`,
  is a proposal (see Rules below).

## Rules

- Confirm the branch before the first edit. Edit only `dev`, never `main` or `master`.
- Do not edit generated code, comment code out to compile, or push. Read `d:\src\git\Viking-Net4.8` only for parity; never edit it, since the client loop owns it.
- Stage by path only.
- **`.proto` files** live only in `gRPC_Protos`. A field number, name, type, or enum value change is a wire-format change: proposal only.
- **Config and secrets.** Connection strings and credentials come from configuration (`appsettings`, `.env` under `D:\Docker\Builds\`). Never write secrets, filled-in env files, or `secrets.json` into a commit, the ledger, or a report.
- **No production data.** SQL and server tests run only against the throwaway SQL container (`local-sql` profile of `Servers/GrpcAnnotationService/docker-compose.yml`, database `AnnotationTest`), never against `OpR-Marc-DB2` or any real annotation database.
