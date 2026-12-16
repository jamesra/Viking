0008. Export Frames and Capture Screen keep reusing existing tile files
=======================================================================

:Status: accepted
:Date: 2026-10-29
:Decision id: D-ExportResume, Viking client improvement loop

Context
-------

``SectionViewerControl.ExportImage`` skips any tile PNG that already exists. Tile names carry no overlay flag, so a re-run with overlays toggled or after annotation edits silently keeps the old image, and a crash can leave a truncated PNG. The sibling Export Tiles also resumes. The options were:

- A: always render and overwrite via a temp file; no resume.
- B: keep resume, but put the overlay flag and tile size in the name and accept an existing file only if it is a valid PNG of the expected size.
- C: leave as is and document that existing files are reused.

Decision
--------

Option C, stated in the UI. The answer is recorded in the ledger as: "C, in the UI: keep reusing existing tile files, and say so in the Export Frames / Capture Screen dialogs (existing files in the folder are reused; use a new or empty folder to re-render). Users are expected to name folders properly." (James Anderson, chat 2026-10-29; not a verbatim quote.)

Consequences
------------

Commit ``8f7439e6`` added the notice to the Export Frames and Capture Screen dialogs and to the usage page; export behavior is unchanged. To re-render, a user picks a new or empty folder. A damaged PNG left by a crash is still reused.
