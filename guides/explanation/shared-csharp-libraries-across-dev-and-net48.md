# Shared C# libraries across `dev` and `Net4.8`

Why the Viking repository's core libraries exist twice, how the two copies drift apart, and how a fix reaches both.

The libraries in question decide where an annotation sits in the tissue: `Geometry` and `Geometry.Core` (shapes and
the tile and section transforms), `VolumeModel` (reads a volume's VikingXML and builds its transforms) and
`AnnotationInterfaces` (the shared annotation types). A bug fixed in only one copy means two programs can put the same
location in different places, and a cell traced in one may not line up when it is measured or exported through the
other.

## Two branches, one repository

The Viking repository has two long-lived branches, checked out side by side
([Build and test the tools from source](../how-to/build-and-test-from-source.md)):

| Branch | Holds | Uses the shared libraries in |
|---|---|---|
| `Net4.8` | The Viking client annotators install (WCF), VikingAU, the WCF annotation server | The client and its annotation layer (`WebAnnotation`), VikingAU |
| `dev` | Servers, containers, the gRPC client and Jotunn, MonogameTestbed, `gRPC_Protos` | The gRPC client, VikingAU, the section correction builder, the gRPC annotation types |

The branches are never merged into each other. Each keeps its own copy of every shared library,
with its own project files: the target frameworks in `Geometry.csproj` and `AnnotationInterfaces.csproj`, for example,
are not the same on the two branches. So the same file name can hold different code, and a test that passes on one
branch says nothing about the other.

## How fixes are kept in step

The rule is the repository's `repo-roles` rule (`.cursor/rules/repo-roles.mdc`, on both branches):

1. A change to the client and the libraries it uses lands in `Net4.8` first, because that is what annotators run.
2. The same change is made in `dev` in the same piece of work, wherever `dev` has the same code.
3. A fix made first in `dev` that affects the WCF client goes back to `Net4.8` the same way.
4. Server and container code lives only in `dev`; the WCF annotation server lives only in `Net4.8`.

The steps, with the order of commits, are in
[Change Viking client code](../how-to/make-a-cross-repo-change.md#change-viking-client-code).

A port is a new commit on the other branch, never a merge. Its message names the commit it copies, for example
"(port of Net4.8 3a721888a)". When much has piled up, a batch port merges the affected files three ways (the last
common baseline, `dev`, `Net4.8`) and resolves conflicts toward the branch's own client, saying in the message what
was adapted (for example WCF store calls rewritten for the gRPC stores).

## Where they drift, and why

- **Different clients underneath.** `Net4.8`'s annotation layer talks to the WCF server and SQL geometry types;
  `dev`'s talks gRPC and uses its own shape types. A library change that touches those calls has to be rewritten,
  not copied.
- **Different users on `dev`.** On `dev`, `VolumeModel` and `AnnotationInterfaces` are also built into server code
  (the section correction builder) and the gRPC types. A change there can need a server deploy as well as a client
  release ([From a commit to a running service](from-a-commit-to-a-running-service.md)).
- **Fixes not yet ported.** The rule asks for the mirror "on a best-effort basis", so some fixes wait. Until they are ported, a tool on the
  other branch keeps the old behaviour.
- **Fixes that need other code first.** A fix ports alone only when the code it changes exists on both branches.
  The flagging of sections registered through a failed `.stos` ported straight to `dev` (864e0d75f, "port of Net4.8
  766491e04, D-FaultedStosLoad"). The per-level quantization rule for quantized sections (`CrushLevelRule`, Net4.8 fda771fb5)
  cannot: `dev` has none of the quantized-section code it builds on (`Clients/VolumeModel/CrushInfo.cs`, the per-tile
  shader affine), so it waits for that code to be ported with it.

To see what is waiting, list recent commits to the libraries on `Net4.8`, then look for their ports on `dev` (from a
`dev` checkout, after `git fetch origin Net4.8`):

% check: skip compares two branches of a local checkout
```bash
git log origin/Net4.8 --since=2026-11-01 --format='%h %s' -- Geometry Geometry.Core Clients/VolumeModel AnnotationInterfaces
git log origin/dev --grep='port of Net4.8' --format='%h %s'
```

A commit on the first list whose short hash, or whose change, is not on the second is a candidate to port.

## What this means when you change them

- Run the tests on both branches (`GeometryTests` exists on both).
- Name the counterpart commit in each commit message, so either side can be traced.
- A file format the libraries read (`.mosaic`, `.stos`, VikingXML) has readers outside Viking too; see
  [Transform files across the repositories](https://github.com/jamesra/nornir/blob/dev/guides/explanation/transform-files-across-the-repositories.md).

## Related pages

- [Annotation data model](https://connectomes.pitt.edu/explanation/annotation-data-model.html): what the annotation types mean in the tissue.
- [Architecture: containers](https://connectomes.pitt.edu/explanation/architecture/containers.html): which programs run where.
