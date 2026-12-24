# 0014. Hamr saves glTF by default, enlarged or at true size

Status: accepted
Date: 2026-12-23
Decision id: q002329, q002330 and q002331, viking-hamr-improve-loop

## Context

Hamr wrote only COLLADA, which current Blender (version 5) no longer opens, and the file stated the volume's pixel size as
its unit. Two questions had to be settled before the first release.

Format:

- (a) glTF (`.glb`) by default, COLLADA as a second choice;
- (b) OBJ by default;
- (c) COLLADA only.

Scale: a cell is a few hundred micrometres wide. Written with its correct size in metres, it is too small to see in many
programs.

- (a) two choices when saving: enlarged (the default) and true size;
- (b) true size only;
- (c) enlarged only.

## Decision

Format, option (a):

> "A. Write glTF (.glb) by default, keep COLLADA as a second choice"
>
> — James Anderson, review site q002329, 2026-12-23

Scale, option (a). It followed from this answer about units:

> "I want correct units.  The problem I find is that those units make renderings often invisible in 3rd party apps."
>
> — James Anderson, review site q002330, 2026-12-23

> "A. Two choices when saving: enlarged (default) and true size"
>
> — James Anderson, review site q002331, 2026-12-23

## Consequences

- Commit 4c58d6892. Save Mesh offers glTF and COLLADA, each enlarged (1 m stands for 1 µm) or at true size.
- Every file states its scale twice: in the format's own unit, and in the name of one object above the mesh. A measurement
  taken in an enlarged file is in micrometres where the program shows metres.
- The command line's `-o` keeps writing `.dae` files under their old names, now enlarged, so scripts find them.
