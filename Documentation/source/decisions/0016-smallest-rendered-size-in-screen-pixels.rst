0016. Smallest Rendered Size is on-screen pixels for every shape; defaults 8, 8 and 8
=====================================================================================

:Status: accepted
:Date: 2026-12-18
:Decision id: D-SmallestRenderedSizeUnit and D-PrefDesignerDefaults, Viking client improvement loop

Context
-------

Annotation Preferences describes Smallest Rendered Size as the minimum on-screen diameter before an annotation is hidden.
Polygons compared the smaller side of their bounding box in on-screen pixels (``LocationCanvasView.IsPolygonVisible``
divides by the camera downsample). Circles (``CircleView.IsCircleVisible``) and lines and curves
(``LocationLineViewBase.IsVisible``) compared volume pixels. At the old default of 1 the difference hid almost nothing.

James had chosen new defaults (Smallest Rendered Size 8, polygon point radius 8, segmentation point radius 8, chat
2026-10-29), on condition that the unit be checked first. At 8 in volume pixels, every circle under 8 volume pixels across
and every line narrower than 8 volume pixels would be hidden at every zoom, so the unit went back to him. The options were:

- A: set 8 as it is; small circles and thin lines never draw.
- B: set 8 and make the circle and line checks use on-screen pixels, as polygons and the dialog text do.
- C: set the two point radii to 8 now and keep Smallest Rendered Size at 1.

Decision
--------

B, answered on the review site (question q002060, 2026-12-18).

Consequences
------------

- ``CircleView.IsCircleVisible`` and ``LocationLineViewBase.IsVisible`` divide by ``Camera.Downsample`` before comparing
  with the setting. Zoomed in, small circles and thin lines draw; zoomed out, more of them hide (at downsample 64, circles
  under 512 volume pixels across).
- Defaults in ``Settings.settings``, ``Settings.Designer.cs`` and the dialog's Reset to Defaults: Smallest Rendered Size
  8, PolygonPointRadius 8, SegmentationPointRadius 8. ``AnnotationPreferencesResetToDefaultsTests`` pins them, and
  ``SmallestRenderedSizeTests`` pins the on-screen unit for circles.
- Users who saved their own value keep it; only new installs and Reset to Defaults get 8.
