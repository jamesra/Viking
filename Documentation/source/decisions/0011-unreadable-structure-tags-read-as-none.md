# 0011. Unreadable stored tags read as none, and a later save clears them

Status: accepted
Date: 2026-12-16
Decision id: D-UnreadableAttributesOnSave, viking-server-improve-loop

## Context

Commit 6bfbbb82 lets the gRPC client load a structure, structure type or location whose stored `Tags` it cannot parse
(an xml fragment with several roots, such as `<Attrib Name="Rod"/><Attrib Name="Bipolar"/>`) with no tags, instead of
failing the whole batch. The client sends its tags on every save and the service writes them, so saving any change to
such an object (a label edit, a moved location) erases the stored tags, which SQL, OData and export could still read.
Before 6bfbbb82 the object could not load at all, so nothing overwrote them. It is not known whether any real row holds
such a fragment; the WCF client parses the same strings unguarded, so few or none are expected. Options:

- A: keep as committed (unreadable tags read as none; a later save of that object clears them in the database);
- B: keep the unread string with the object and send it back on save until the user edits that object's tags;
- C: read multi-root fragments as tags (an attribute parser change, mirrored to the WCF client);
- D: revert 6bfbbb82 and 409160e4: fail the load, with the reason in the status bar, until the row is repaired.

## Decision

Option A: no code change.

> "A"
>
> — James Anderson, review site q002078, 2026-12-16

## Consequences

- One unreadable row no longer stops a batch from loading in the gRPC client.
- Saving such an object from the gRPC client replaces its stored tags with the tags the client holds (none, unless the
  user adds some). The old string is lost unless the database is restored.
- To size the risk on a volume, count the rows first (not run by the loop):
  `SELECT COUNT(*) FROM Structure WHERE Tags.exist('/*[2]') = 1 OR Tags.exist('/text()') = 1`, and the same for
  `Location` and `StructureType`.
