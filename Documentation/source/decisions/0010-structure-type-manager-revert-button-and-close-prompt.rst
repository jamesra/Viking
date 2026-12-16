0010. F7 structure type manager: Close becomes Revert, and X asks to save
=========================================================================

:Status: accepted
:Date: 2026-10-29
:Decision id: D-StructureTypeCloseSemantics, Viking client improvement loop

Context
-------

In the F7 Structure Type Manager the button captioned "Close" only refetched the selected type (and was disabled when nothing was dirty); it never closed the window. Closing with X left edits live in the store for any later Save to commit. The options were:

- A: Close just closes.
- B: Close and X revert all dirty edits, then close.
- C: rename the button to Revert and add a separate Close.
- D: leave as is.

Decision
--------

Rename the button and ask on X. The answer is recorded in the ledger as: "Rename the Close button to Revert, keeping what it does now. When the user closes the window with X while structure-type edits are pending, ask whether to save them or just close and leave them pending." (James Anderson, chat 2026-10-29; not a verbatim quote.)

Consequences
------------

Commit ``1fed1dd3`` renamed the button to Revert and added ``StructureTypeManagerClosePrompt``, which asks to save or just close when X is used with pending edits. Closing without saving leaves the edits pending in the store.
