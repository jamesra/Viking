0011. Wire the F7 Create New Type button to the existing create-type flow
=========================================================================

:Status: accepted
:Date: 2026-10-29
:Decision id: D-F7CreateNewTypeStub, Viking client improvement loop

Context
-------

The "Create New Type" button in the F7 structure type management window had no command and no click handler. New types were created elsewhere (``StructureType`` and ``StructureTypesTree``). The options were:

- A: hide the button until implemented.
- B: wire it to the existing create-type flow.
- C: leave as is.

Decision
--------

Option B. The answer is recorded in the ledger as: "B: wire Create New Type to the existing create-type flow (StructureTypesTree / StructureType create)." (James Anderson, chat 2026-10-29; not a verbatim quote.)

Consequences
------------

Commit ``8c0bce4a`` made the button open the create-type dialog, shared the create code with ``StructureTypesTree``, and added a wiring test. Create-type logic stays in one place.
