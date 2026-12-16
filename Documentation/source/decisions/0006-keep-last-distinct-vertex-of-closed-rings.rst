0006. Fix DouglasPeuckerReduction so closed rings keep their last distinct vertex
=================================================================================

:Status: accepted
:Date: 2026-10-29
:Decision id: D-ClosedRingDouglasPeucker, Viking client improvement loop

Context
-------

``CurveExtensions.DouglasPeuckerReduction`` never kept the last distinct vertex of a closed ring. It had been worked
around for ``ReduceExteriorRing``, but the auto-polygonize simplification and the SQL pre-simplify step still dropped
that vertex. A proper fix changes auto-polygonize outlines and breaks one test
(``CreatedShapeSimplifyKeepsALobeTheLooserThresholdCuts``) whose expectation relied on the bug. The options were:

- A: fix ``DouglasPeuckerReduction`` itself and re-pin the lobe test to the corrected outline.
- B: fix only the two remaining callers.
- C: leave segmentation and the SQL pre-simplify as they are.

Decision
--------

Option A. The answer is recorded in the ledger as: "A: fix DouglasPeuckerReduction itself so every caller keeps the
last distinct vertex, and re-pin the auto-polygonize lobe test to the corrected outline." (James Anderson, chat
2026-10-29; not a verbatim quote.)

Consequences
------------

Commit ``5a10f4b2b`` fixed the reduction in ``Geometry/CurveFitting`` and re-pinned the lobe test; new geometry tests
cover closed rings. Every caller now keeps the last distinct vertex, so auto-polygonize outlines can differ slightly
from those of earlier builds. A new caller must not re-implement the workaround.
