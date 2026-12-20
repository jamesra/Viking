0019. Test Shift and Ctrl as flags, ignoring other modifiers
============================================================

:Status: accepted
:Date: 2026-10-10
:Decision id: D-ModifierKeyFlags, Viking client improvement loop

Context
-------

``KeysExtensions.ShiftPressed``, ``CtrlPressed`` and ``ShiftOrCtrlPressed`` (``Clients/Viking/WebAnnotation/Extensions.cs``)
compared ``Keys`` for equality, so Ctrl+Shift, or Shift or Ctrl with Alt held, counted as neither key pressed. Pen and
mouse annotation actions and Shift-slowed wheel scaling stopped without a message. The options were:

- flag test: ``(key & Keys.Shift) != 0``; Ctrl+Shift triggers both, Alt is ignored.
- exact modifiers, but ignore Alt only.
- keep the equality tests.

Decision
--------

Flag test. The answer is recorded in the ledger as:

    flag test (Ctrl+Shift triggers both; Alt ignored)

-- James Anderson

Consequences
------------

- Shift and Ctrl actions work while other modifiers are held. Ctrl+Shift triggers both the Shift and the Ctrl
  behaviour in ``LocationCircleView``, ``LocationInteriorHoleView``, ``LocationClosedCurveView``, ``LocationLineView``
  and ``TranslateScaleCommandBase``. Commit ``12c3478bb``.
- A new Ctrl+Shift action in those views must check for it before the single-modifier cases.
