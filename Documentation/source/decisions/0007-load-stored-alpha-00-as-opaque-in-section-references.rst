0007. Load a stored channel alpha of 00 as opaque in section-references.json
============================================================================

:Status: accepted
:Date: 2026-10-29
:Decision id: D-SectionRefAlpha, Viking client improvement loop

Context
-------

Channel colors in ``section-references.json`` reloaded with alpha 0 because ``FromDto`` read the saved ``#FFRRGGBB`` with inverted alpha. Re-saving then wrote ``#00RRGGBB``, so existing files mixed both forms. The options were:

- A: parse ARGB but treat alpha 00 as opaque (heals both forms, file bytes unchanged).
- B: ignore stored alpha and always load A=255.
- C: plain ARGB parse (files saved during the bug become transparent).
- D: leave as is.

Decision
--------

Option A, as a temporary band-aid. The answer is recorded in the ledger as: "A: treat alpha 00 as opaque when loading section-references.json, to heal files saved during the bug. It is a temporary band-aid: around 2026-11-29 go back to a plain ARGB parse and remove it. Mark it in the code with that date." (James Anderson, chat 2026-10-29; not a verbatim quote.)

Consequences
------------

Commit ``9e55dbda`` made ``SectionReferenceSettings`` load alpha 00 as opaque and added tests; the code carries a TODO dated 2026-11-29 to remove the rule and return to a plain ARGB parse. After that date a file still holding ``#00RRGGBB`` colors loads transparent.
