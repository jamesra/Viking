# 0001. Gate the segmentation diagnostics log on a debug flag

Status: accepted
Date: 2026-11-23
Decision id: D-H14DebugLog, viking-server-improve-loop

## Context

The viewer appends diagnostic lines to `%TEMP%\viking-seg-diag.log` (`SegmentationDiag.Log`) from the mouse-down and
double-click paths (`Command.cs`, `DefaultCommand.OnMouseDoubleClick`, `AnnotationOverlay.TryHandleMouseDoubleClick`,
`AutoCirclePolygonizeController`) and the segmentation commands. It was bring-up instrumentation for tiled
segmentation, and it writes to disk on every click in production. Options on the table:

- remove it (one commit);
- keep it until segmentation bring-up ends.

## Decision

Keep the diagnostics, but write them only while a relevant debug flag or area is enabled. Neither of the offered
options was chosen. The answer is recorded in the ledger as: "Make log conditional on debugging a relevant area of the
code (not unconditional; gate on a relevant debug flag / area)." (chat 2026-11-23, James Anderson). The exact words
were not stored as a quotation.

## Consequences

- No code changed with this record. The gating is a later change to `SegmentationDiag` (one check inside `Log`
  covers every call site).
- `SegmentationDiag.cs` and its call sites also exist in the WCF client (`Viking-Net4.8`, branch `Net4.8`), so the
  same change has to be mirrored there; the loop records it in `mirrorPending`.
- The flag must be off by default, so a release build does no disk write per click.
