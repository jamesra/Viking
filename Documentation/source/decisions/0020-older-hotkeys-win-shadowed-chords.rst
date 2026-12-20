0020. Older hotkeys keep their keys; newer shadowed ones move
=============================================================

:Status: accepted
:Date: 2026-10-18
:Decision id: D-HotkeyShadow, Viking client improvement loop

Context
-------

Several hotkeys in the default user settings (``Clients/Viking/WebAnnotation/UserSettings.xml``) never fired.
``AnnotationOverlay.OnKeyDown`` consumed F6, F7 and F8 for its own actions (favourite structure types, structure
type management, resubmit auto-polygonize) before the settings' tag toggles saw them; Ctrl+Z went to Undo; and the
duplicate chords Shift+R and Shift+M made the second entry of each pair dead. The options were:

- A: rebind the dead settings entries to free chords.
- B: move the hard-coded F6/F7/F8 actions so the settings' toggles win.
- C: leave them and document the dead chords.
- D (with A or B): make the repo copy a clean source of truth and add a test that fails on duplicate or shadowed
  chords.

Decision
--------

Keep the oldest behaviour on each key, remap the newer one, then D. The answer is recorded in the ledger as:

    A, B keep the oldest behavior, remap newer behavior, then D

-- James Anderson

Consequences
------------

- Resubmit auto-polygonize moved from F8 to Shift+F8 (commit ``c87c1b7b8``).
- In the settings file: In Progress F6 to F4, Check F7 to Shift+F4, IPL-GCL Boundary Ctrl+Z to Ctrl+Shift+I, Region
  Boundary Shift+R to Ctrl+Shift+R, Marker Shift+M to Ctrl+Shift+M (commit ``1c6fe3160``). The server-hosted copy
  of the settings must match the repo copy.
- ``OverlayHotkeysTests`` fail when a settings chord duplicates another or is consumed by ``OnKeyDown``.
- F6 and F7 kept their hard-coded actions because the settings entries' dates are unknown; Ctrl+Z kept Undo.
