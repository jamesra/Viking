# 0008. Delete the unused UIObjectsShared project

Status: accepted
Date: 2026-12-16
Decision id: D-UIObjectsShared, viking-server-improve-loop

## Context

`Clients/Viking/UIObjectsShared` (about 870 lines) was in no solution, and no project referenced it. Its classes were a
near copy of `Clients/Viking/NGVV/Objects`, so a fix in one would silently miss the other. Deleting a whole project is
not reversible from a loop's point of view, so the loop asked first. Options:

- approve deletion (`git rm`, one commit);
- keep.

## Decision

Delete it.

> "delete"
>
> — James Anderson, review site q002075, 2026-12-16

## Consequences

- The project is gone from the tree (commit a824075c5); `NGVV/Objects` is the only copy of those classes.
- `Clients/Viking.sln` builds as before (its known `AnnotationVizLibSimpleODataClient` errors are unrelated).
- Git history keeps the files if any of them is ever wanted again.
