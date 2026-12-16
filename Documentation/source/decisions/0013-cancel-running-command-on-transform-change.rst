0013. Cancel the running command when the volume or section transform changes
=============================================================================

:Status: accepted
:Date: 2026-12-05
:Decision id: D-CancelCommandOnTransformChange, Viking client improvement loop

Context
-------

``SectionViewerControl`` carried three "TODO: Cancel the active command" notes. Channel changes are display-only and need no cancel. A volume or section transform change is geometric: an in-progress command holds volume-space points placed under the old transform, so saving maps them through the new one and misplaces the annotation. The options were:

- cancel the command on a transform change (and remove the channel TODO without cancelling).
- remap the command's points to the new transform.
- block the transform menu while a command is active.
- leave as is and delete the TODOs.

Decision
--------

Cancel the command. The answer, relayed in the loop's question list as item 21 (option a):

> "21) a  (option a: cancel the command, discarding the drawing)"

-- James Anderson, chat 2026-12-05

Consequences
------------

Commit ``9a1ee81f`` cancels the running command when the volume or section transform changes, leaves it running on channel changes, and adds ``TransformChangeCancelTests``. A half-drawn annotation is discarded on a transform switch.
