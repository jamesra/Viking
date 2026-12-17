# 0013. Structure delete stays recursive, and the client says how many child structures go with it

Status: accepted
Date: 2026-12-16
Decision id: D-DeepDeleteScope, viking-server-improve-loop

## Context

`DeepDeleteStructure` (called by the gRPC annotation service and by the `DeleteUnlocatedStructures` repair script; the
WCF annotation service does not call it) deletes a structure's child structures too, which the delete prompt never
mentioned (the WCF client asks "Delete X and its N locations?"). DBVersion 106 (commit 3ba9240a, not deployed) widens it
from direct children to all descendants, which fixes a foreign-key failure on 13 RC1 and 6 RC2 chains. Options:

- (a) keep the recursive delete; clients say how many child structures (all levels) will be deleted before deleting;
- (b) refuse to delete a structure that has child structures; the user deletes or re-parents them first (106 becomes
  a refusal);
- (c) keep 106 as it is, with no prompt change.

## Decision

Option (a).

> "a"
>
> — James Anderson, review site q002080, 2026-12-16

## Consequences

- Commit a838d6e2a. The gRPC Viking client (`Clients/` on `dev`) counts the structures under the one being deleted, at every level,
  before it asks (`IStructureStore.NumberOfDescendantStructures`, one `GetChildStructures` call per structure found, at
  most 8 at a time). The question becomes "Delete Cell #180, its 12 locations and its 35 child structures (all
  levels)?"; a structure with no child structures keeps the old question. Nothing is deleted when either count cannot
  be read.
- Deleting a cell with thousands of child structures waits for that many calls before the question appears.
- DBVersion 106 stays as written; deploying it is the user's step.
- Follow-up: the WCF client (Viking-Net4.8) needs the same question. Its `StructureDeletePrompt.Question` and
  `Structure.Delete` are the same code, and its store needs a descendant count from the WCF service. Recorded in the
  loop's `mirrorPending`.
