0004. Hide Change Shape > Curve until circle and polygon conversion exists
===========================================================================

:Status: accepted
:Date: 2026-10-29
:Decision id: D-ChangeShapeCurveStub, Viking client improvement loop

Context
-------

On a circle or polygon location, the context menu item Change Shape > Curve did nothing. The item was created in
``Location_ViewModelBase`` but its handler was an empty ``case`` (a stub since commit ``6e5e4cb9``), so the user
clicked and saw neither a result nor a message. The options were:

- A: hide the item until the conversion is implemented.
- B: implement the conversion (this needs a design: how an open curve is fitted to the outline and what happens to the
  area).
- C: leave it as it is.

Decision
--------

Option A. The answer is recorded in the ledger as: "A: hide Change Shape > Curve for circles and polygons until the
conversion is implemented." (James Anderson, chat 2026-10-29; not a verbatim quote.)

Consequences
------------

Commit ``00df3dd3a`` removed the menu item and its empty handler branch, and added ``ConvertShapeMenuTests`` to pin
that the menu offers only conversions that work. Converting to an open curve is still not implemented. When someone
implements it, they should add the menu item back together with the conversion and its design note.
