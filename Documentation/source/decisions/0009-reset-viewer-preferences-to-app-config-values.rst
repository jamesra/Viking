0009. Viewer Preferences Reset to Defaults restores the app.config values
=========================================================================

:Status: accepted
:Date: 2026-10-29
:Decision id: D-ViewerPrefDefaults, Viking client improvement loop

Context
-------

The Reset to Defaults values in ``ViewerPreferencesDialogViewModel`` matched none of the shipped defaults, and ``Settings.settings``, ``Settings.Designer.cs`` and ``app.config`` disagreed with each other. ``app.config`` is what applies at runtime. The options were:

- reset to the ``app.config`` values and pin them with a test.
- keep the view-model values and change the settings files to match.
- keep as is.

Decision
--------

Reset to the ``app.config`` values. The answer is recorded in the ledger as: "Reset restores the app.config values (count 25, accel 1.0, P500 D300 I0.01, vel 0.01, pos 0.01). Bring Settings.settings and the Designer in line, and pin it with a test." (James Anderson, chat 2026-10-29; not a verbatim quote.)

Consequences
------------

Commit ``440de994`` set the view-model constants to those values, aligned ``Settings.settings`` and the Designer, and added a test that pins them. A later change to a default must change all of these together.
