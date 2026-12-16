0012. Structure Delete confirms, checks rights, then deletes at once
====================================================================

:Status: accepted
:Date: 2026-10-29
:Decision id: D-StructureDeleteSave, Viking client improvement loop

Context
-------

The right-click Delete on a structure only marked it DELETE locally; the save was commented out since 2014, so the delete fired at some unrelated later save. Making it immediate is risky because the server deletes the structure's links and the Location foreign key cascades, so one click could erase every location of a cell with no undo. The options were:

- A: save immediately, ideally after a confirmation naming the structure and its location count.
- B: keep it local and delayed, and document it.
- C: leave as is.
- D: remove the Delete menu item.

Decision
--------

Option A plus a rights check. The answer is recorded in the ledger as: "A plus a permission check: delete immediately (Remove, then Save, catching FaultException and showing the fault message) after a Yes/No confirmation that names the structure and how many locations will be erased. When the current user is not the structure's creator (compare usernames), also require the Review access level; refuse with a message otherwise. The server remains the authority on rights." (James Anderson, chat 2026-10-29; not a verbatim quote.)

Consequences
------------

Commit ``c901c89a`` added ``StructureDeletePrompt`` (confirmation and rights check) and made the delete save at once; follow-up ``044d94a9`` also handles a save the store rejects by returning false. The server still decides rights; the client check only avoids a pointless request.
