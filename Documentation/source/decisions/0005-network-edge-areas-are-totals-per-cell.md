# 0005. Network edge areas are totals per cell, not per link direction

Status: accepted
Date: 2026-12-05
Decision id: D-NetworkEdgeAreaDirection, viking-server-improve-loop

## Context

A Network export edge carries `TotalSourceArea` and `TotalTargetArea`, summed from the spatial cache of the linked
child structures. A non-directional edge (gap junction, adherens) folds together the links drawn in either direction
between its two cells, so its links' source children can lie on either cell. The totals followed each link's drawing
direction, so they were not the areas on the edge's `SourceStructureID` and `TargetStructureID` cells. On RC1 cell 514
(1 hop, 1042 edges), 83 non-directional edges hold links drawn both ways; against a per-cell total the difference was
median 0.3%, max 27%, more than 5% on 11 edges. The behaviour predates the 2026-12-05 export rewrite and was
documented in `export/files.rst`. Options:

- a: per-cell totals: `TotalSourceArea` = the children on the `SourceStructureID` cell, `TotalTargetArea` = those on
  the `TargetStructureID` cell;
- b: keep link-direction totals (documented);
- c: report one `TotalArea` only for non-directional edges.

## Decision

Option a. The answer recorded in the ledger is "a: per-cell totals (TotalSourceArea = area on the edge Source cell,
TotalTargetArea = Target cell); update files.rst; recheck RC1 cell 514 83 edges" (James Anderson, chat 2026-12-05,
relayed by the Dispatcher session: "144. 1").

`ODataNeuronFactory` records each linked child's cell on the graph (`NeuronGraph.ChildParentIDs`), and
`ODataSpatialDataFactory` swaps the ends of a link whose source child lies on the edge's target cell before summing.
`MinZ` and `MaxZ` span the children on the source cell.

## Consequences

- Directional edges (synapses) are unchanged: their source children always lie on the source cell. On RC1 cell 514
  after the change, the source total changed on 82 of the 83 mixed edges and on no other edge.
- `LinkedStructures` still lists each link as it was drawn, so a reader who sums its children by direction gets the
  old numbers; summing by parent cell gives the exported ones.
- A loop (both ends on one cell) keeps the link direction, since both sides are the same cell.
- A graph built by a factory that does not fill `ChildParentIDs` keeps link-direction totals. The Net4.8 copy of
  `AnnotationVizLib` and `AnnotationVizLibODataClient` needs the same change.
