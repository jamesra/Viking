0001. Remove the orphaned UIObjectsShared project only after checking nothing uses it
======================================================================================

:Status: accepted
:Date: 2026-10-29
:Decision id: D-UIObjectsShared, Viking client improvement loop

Context
-------

``Clients/Viking/UIObjectsShared`` (872 lines) was in no solution and had no ``ProjectReference`` anywhere. It was a
near-identical copy of ``Clients/Viking/NGVV/Objects/*``. The loop asked whether to delete it (options: delete, keep).
James believed it held UI interfaces imported by other projects, for example the Bookmarks and Measurement extensions.

Decision
--------

Delete it only if it is truly unused. First verify that there is no ``ProjectReference``, no linked ``Compile``
items, no reflection or extension loading and no copy in the extension projects; if anything uses it, keep it and
report why. The answer is recorded in the ledger as: "Delete only if truly unused. James thought it held UI
interfaces imported by other projects (e.g. the Bookmarks and Measurement extensions). First verify nothing uses it:
no ProjectReference, no linked Compile items, no reflection or extension loading, no copy in the extension projects.
If anything uses it, keep it and report why." (James Anderson, chat 2026-10-29; not a verbatim quote.)

Consequences
------------

The checks found no use, and commit ``869883629`` removed the project. Later reads of the extension code should treat
``Clients/Viking/NGVV/Objects`` as the only home of those interfaces. If a future search finds a reference to
``UIObjectsShared``, it is stale and should be removed rather than the project restored.
