# 0004. The gRPC annotation service enforces permitted structure links

Status: accepted
Date: 2026-12-05
Decision id: D-PermittedLinksEnforce, viking-server-improve-loop

## Context

The `PermittedStructureLink` table lists which structure types may be linked (`CreateUpdateSharedCatalog.sql` fills it from the links
already stored). Nothing enforced it: the gRPC `CreateStructureLink` accepted any pair of structures, the gRPC client
did not check, the WCF annotation service and the SQL schema do not check either, yet the gRPC reference pages and the
methods paper said the pair must be permitted. Options:

- a: enforce in the gRPC `CreateStructureLink` (a behaviour change; existing non-permitted links stay);
- b: correct the docs to say the table is advisory;
- c: enforce in the client only.

## Decision

Option a. The answer recorded in the ledger is "a: enforce PermittedStructureLink in gRPC CreateStructureLink;
existing links stay; WCF production unchanged" (James Anderson, chat 2026-12-05, relayed by the Dispatcher session:
"137. Option 1").

The rule, as implemented in `StructureService`:

- A row (S, T) allows a link from a type-S structure to a type-T structure, whether the link itself is bidirectional
  or not. A row with `Bidirectional` set also allows T to S. Types match exactly; a parent type's row does not cover
  its child types.
- A refused link is answered with `FailedPrecondition`, naming both structures and both structure types, and nothing
  is saved.
- `UpdateLinks` applies the same rule to the links it inserts, so the batch path is not a way around it. A batch with
  one refused insert saves nothing.

## Consequences

- Links already stored are never checked or removed. Updating a stored link's `Bidirectional` or `Tags` works even
  when its type pair is no longer permitted, and creating a stored pair again still answers `AlreadyExists`.
- An annotator who links two structures whose types have no row sees the refusal in Viking; someone with the right to
  edit structure types adds the row (Structure Type manager, or `PermittedStructureLinks.CreatePermittedStructureLink`).
- The WCF annotation service is unchanged, so links created through it are not checked.
- The test seed (`Servers/AnnotationDatabase/scripts/test-seed.sql`) permits the seed type to link to itself, and the
  integration tests add a row for each type they create before linking.
