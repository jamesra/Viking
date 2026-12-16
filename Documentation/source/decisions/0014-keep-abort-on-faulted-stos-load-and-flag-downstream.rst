0014. Keep aborting the open on a faulted .stos load; flag sections downstream of a failed .stos
================================================================================================

:Status: accepted
:Date: 2026-12-05
:Decision id: D-FaultedStosLoad, Viking client improvement loop

Context
-------

``Volume.Initialize`` aborts the whole open when one .stos load throws. A .stos the server answers with an HTTP error already takes a softer path (null transform, warning, saves on that section refused), but .stos groups are chains, so every section downstream of a missing .stos keeps a transform drawn in the wrong space and is not flagged. The options were:

- keep the abort for faults and fix the chain gap separately.
- skip a faulted .stos and flag the downstream subtree in the same change.
- skip it like an HTTP failure with only that section flagged.
- abort on any .stos failure.

Decision
--------

Keep the abort and fix the chain gap separately. The answer, relayed in the loop's question list as item 22 (option a):

> "22) a  (option a: keep aborting the open, and fix the chain gap separately)"

-- James Anderson, chat 2026-12-05

Consequences
------------

Commit ``766491e0`` left the abort on faults and flagged sections registered through a failed .stos (``Volume.StosLoadFailed``), so they refuse saves and are named in the warning; ``StosChainFailureTests`` cover it. A volume with a faulted .stos still fails to open.
