0003. Remove the per-click H14 logging to viking-seg-diag.log
==============================================================

:Status: accepted
:Date: 2026-10-29
:Decision id: D-H14DebugLog, Viking client improvement loop

Context
-------

Every viewer mouse-down and double-click, every overlay double-click and every auto-polygonize Accept appended a line
to ``%TEMP%\viking-seg-diag.log``. This looked like leftover segmentation bring-up instrumentation that wrote to disk
on each click in production, but it might still have been in use. The options were to remove it in one commit, or to
keep it until segmentation bring-up ended.

Decision
--------

Remove it. The answer is recorded in the ledger as: "approve removal (one cat-11 commit): delete the per-click H14
logging to viking-seg-diag.log." (James Anderson, chat 2026-10-29; not a verbatim quote.)

Consequences
------------

Commit ``1a06bd78a`` removed ``Command.DebugCommandLog`` and its call sites; the mouse handlers bind to
``OnMouseDown`` and ``OnMouseDoubleClick`` directly. ``SegmentationDiag`` and its log file remain for the
segmentation request diagnostics, which are separate from the per-click log. Do not add per-click disk writes back; if
a bug needs click tracing, add it temporarily behind a switch and remove it afterwards.
