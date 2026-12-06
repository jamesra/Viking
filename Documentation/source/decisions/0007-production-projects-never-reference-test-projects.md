# 0007. Production projects never reference test projects; shared test helpers live in a library

Status: accepted
Date: 2026-12-05
Decision id: D-ArchProdRefsTest, viking-server-improve-loop

## Context

The architecture tests (`ArchitectureTests/`) already keep libraries from referencing tests
(`Libraries_NeverReferenceApplicationsHostsOrTests`). The proposed rule "no production project references a test
project" also covers applications and service hosts, and it failed on one reference:
`Clients/MonogameTestbed/MonogameTestbed.csproj` (an application) -> `GeometryTests/GeometryTests.csproj`.

MonogameTestbed draws FsCheck property runs case by case: Delaunay and constrained Delaunay triangulation of
generated meshes and polygons, and polygon intersection. For that it used the FsCheck generators and the static
check methods inside the test project.

Options:

- a: move what MonogameTestbed uses from GeometryTests into a library both reference, then add the rule;
- b: add the rule with MonogameTestbed -> GeometryTests exempted by name;
- c: drop the rule.

## Decision

Option a. The answer recorded in the ledger is "a: move the GeometryTests helpers MonogameTestbed uses into a
library; keep the rule" (James Anderson, chat 2026-12-05, relayed by the Dispatcher session: "134. Option 1").

The new library `GeometryTestSupport` (net48 and net9.0) holds the FsCheck generators and arbitraries, the global
FsCheck seed, the constrained Delaunay model and its command spec, the mesh validation extensions, and two static
classes of property runs, `DelaunayChecks` and `PolygonIntersectionChecks`. Namespaces did not change
(`GeometryTests`, `GeometryTests.FSCheck`, `GeometryTests.Algorithms`). GeometryTests references the library, and its
`[TestMethod]`s call the same runs; MonogameTestbed references the library instead of the test project.
`ProductionProjects_NeverReferenceTestProjects` fails for any reference from a project that is not a test to one
that is.

## Consequences

- `GeometryTestSupport` must not reference a test framework (MSTest, xUnit, NUnit, `Microsoft.NET.Test.Sdk`): the
  architecture tests would then classify it as a test project and MonogameTestbed's reference would fail the rule.
  Property failures are reported by FsCheck's own exceptions, not `Assert`.
- New FsCheck generators that an application needs go in `GeometryTestSupport`; generators only tests use may stay in
  the test projects.
- Projects that reference GeometryTests (MorphologyMeshTest, WebAnnotationTests) get the library through it.
