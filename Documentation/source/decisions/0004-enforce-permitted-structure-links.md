# 0004. The gRPC annotation service enforces permitted structure links

Status: accepted
Date: 2026-12-05

## Context

The `PermittedStructureLink` table lists which structure types may be linked. The reference pages said a link's type pair
must be permitted, but nothing checked it.

## Decision

`StructureService` refuses a new link whose type pair has no row.

- A row (S, T) allows a link from a type-S structure to a type-T structure, whether the link itself is bidirectional
  or not. A row with `Bidirectional` set also allows T to S. Types match exactly; a parent type's row does not cover
  its child types.
- A refused link is answered with `FailedPrecondition`, naming both structures and both structure types, and nothing
  is saved.
- `UpdateLinks` applies the same rule to the links it inserts. A batch with one refused insert saves nothing.

## Consequences

- Links already stored are never checked or removed. Updating a stored link's `Bidirectional` or `Tags` works even
  when its type pair is no longer permitted, and creating a stored pair again still answers `AlreadyExists`.
- An annotator who links two structures whose types have no row sees the refusal; someone with the right to edit
  structure types adds the row.
