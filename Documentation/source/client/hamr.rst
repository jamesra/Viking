####################
Hamr (Viking Mesh)
####################

Hamr builds a 3D mesh of a cell and its child structures (synapses and so on) from the annotations. It tiles the
annotated contours of each section with the Bajaj contour-tiling method, applies the registration correction, and
exports COLLADA (``.dae``) files that Blender and other 3D programs open.

Meshing in the window
---------------------

#. Start ``Hamr.exe``.
#. In the side panel enter the volume (for example ``RC1``) or an OData URL, and the structure IDs to mesh.
#. Press **Mesh**. Slices appear as they are built.

The View menu holds:

* slice status colours (a failed slice is marked red),
* bounding boxes (``B``),
* back-face culling (``K``),
* invert Z (``I``),
* frame the model (``F``).

Right-click a slice to copy its LocationId or to open it in Viking. **File > Save Mesh** writes the COLLADA files to
``Documents\Morphology``.

Command line
------------

``Hamr.exe -s 180 -e RC1 -o C:\out -q`` meshes structure 180 of RC1, saves the files to ``C:\out`` and exits without
opening a window. Without ``-q`` the window opens on the structures given.

=============================  ==========================================================
Option                         Meaning
=============================  ==========================================================
``-s``                         Structure IDs to mesh
``-i``                         Location IDs to mesh
``-e``                         Volume name or OData endpoint
``-b``                         Boundaries
``-xc``                        Mesh only the IDs given, not their children
``--invert-z``                 Invert Z
``-o``                         Output folder for the ``.dae`` files and the failed-slice report
``-q``                         Mesh, save and exit without a window
``-v``, ``-l``                 Trace to the console, trace to a log file
``--correction*``              Registration correction settings
``--stos-group``               Correction group the positions are in
``--contour-simplify-*``       Contour simplification settings
``--timings``                  Print timings
``--odata-concurrent``         Number of simultaneous OData requests
=============================  ==========================================================

Slices that could not be meshed are listed in ``bajajmultitest_failed_slices_<stamp>.txt`` (and
``bajajmultitest_failed_slices.txt``) in the output folder, or in the working directory when ``-o`` is not given.
