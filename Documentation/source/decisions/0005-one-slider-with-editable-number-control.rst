0005. Use one reusable slider-with-number-box control in the preference dialogs
===============================================================================

:Status: accepted
:Date: 2026-10-29
:Decision id: D-SliderEditBox, Viking client improvement loop

Context
-------

The Annotation Preferences dialog (and the viewer preferences dialog) showed slider and number box pairs, each built
separately, and typing a number in the box did not reliably set the value and move the slider. This was a user
request, so the loop recorded it as a decision with no alternative options.

Decision
--------

Build one reusable control and use it for every pair. The answer is recorded in the ledger as: "Do it: make one
reusable slider-plus-editable-number control, use it for every slider/box pair in the preference dialogs, and accept
typed values in range (Enter or focus loss commits; out-of-range or invalid text reverts or clamps visibly)."
(James Anderson, chat 2026-10-29; not a verbatim quote.)

Consequences
------------

Commit ``80c9eb5e9`` added ``SliderWithValueBox`` and ``SliderValueText`` in ``Clients/Viking.UI.WPF/Controls`` and
switched the preference dialogs to them; ``SliderValueTextTests`` pins the parsing and clamping. A new slider and box
pair in a preference dialog should use this control rather than a hand-built pair. Later commits adjusted its keyboard
and focus behaviour, and those changes keep this decision.
