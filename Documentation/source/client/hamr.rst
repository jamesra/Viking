####################
Hamr (Viking Mesh)
####################

Hamr builds a 3D mesh of a cell and its child structures (synapses and so on) from the annotations. It tiles the
annotated contours of each section with the Bajaj contour-tiling method, applies the registration correction, and
saves the result as glTF (``.glb``), which Blender and most other 3D programs open, or as COLLADA (``.dae``).

Meshing in the window
---------------------

#. Start ``Hamr.exe``. Until the first mesh starts, the 3D area says what Hamr does and what to do first.
#. In the side panel choose the **Volume** (for example ``RC1``). The list holds the volumes your account can see; you can
   also type an OData URL.
#. In **Structure IDs or labels**, enter what to mesh (for example ``180``).
#. Press **Mesh**. Slices appear as they are built. A slice is the gap between two neighbouring sections.

While a cell loads or meshes, the **Mesh** button is a **Stop** button. After a stop, the structures that are finished stay
on screen and can be saved, and the status bar says how many there are, for example "Stopped: 86 of 587 structures are
finished". When a run is through, it says for example "Meshed 587 structures: your structure and its child structures
(synapses and so on)". When none is finished, the 3D area is empty again. Press **Mesh** to start over.

The structure box takes several entries, separated by commas:

==========================  ===========================================================================
Entry                       Finds
==========================  ===========================================================================
``180``, ``180-185``        These structure IDs. Spaces can separate them too.
``CBb3``                    Every cell whose label contains this text
``CBb?``, ``CB*n``          Whole labels, where ``?`` is one character and ``*`` any number of them
``"CBb3"``                  Exactly this label
``/^CBb[34]$/``             Labels that fit this regular expression
==========================  ===========================================================================

A range typed in the window can hold at most 1,000 IDs, because Hamr asks the volume for each one.

Upper and lower case do not matter. When a label fits several cells, Hamr lists them and you choose which to mesh.

The side panel has an **Advanced** section, closed at the start, with the registration correction, the stos group and
the contour vertex spacing and tolerance. Most meshes need none of them; each has a tooltip that says what it does. The
stos groups are the corrections that the correction service publishes for the volume. Hamr picks the volume's own group;
**None** turns the correction off. The **Details** box says which correction was applied, and names the sections where it
had nothing for some of the cell's annotations, such as a damaged section. Outlines there can jump against their
neighbours.

In the 3D view a left drag turns the mesh about the middle of the view. Press ``P`` with the cursor on the mesh to turn
about that point instead; ``P`` again or ``Esc`` lets it go, and so does moving it out of view, zooming far out or
resetting the camera. ``F1`` lists all the mouse controls and keys.

The status bar shows the location IDs and sections of the triangle under the cursor. On a magenta outline it says which
location has no surface to its neighbour. The text in the **Details** box can be selected and copied.

The View menu holds:

* **Problem highlighting**, the slice status colours: being built (gray), waiting to be joined (blue), small flaw
  (yellow), holes or inside-out faces (orange), broken surface (red) and missing surface between linked outlines
  (magenta). A failed slice is marked red, orange or magenta. The tooltip of each names the technical term,
* show progress boxes (``B``),
* hide inner faces (``K``),
* invert Z axis, which turns the view only (``I``),
* reset camera (``F``).

The Help menu opens this tutorial (**Getting started**), lists the hotkeys (``F1``) and shows the version (**About Hamr**).

Right-click a slice to copy its LocationId or to open it in Viking.

Saving a mesh
-------------

**File > Save Mesh** (``Ctrl+S``) asks for a folder, a name and a file type. It starts in
your Downloads folder and suggests the volume and structure as the name, for example ``RC1_180.glb``. Child
structures are saved in the same file, each as its own object below its cell, named by ID and type.

==========================  ===========================================================================
File type                   Use it for
==========================  ===========================================================================
glTF, enlarged              Figures and movies in Blender and most other programs. 1 m in the file is
                            1 µm of tissue, so the cell is easy to find and light. This is the default.
glTF, true size             Measuring in real units, or combining with other true-size models. A cell
                            is a few hundredths of a millimeter across, too small for Blender to show.
COLLADA, enlarged           Programs that do not open glTF. Blender 5 no longer opens COLLADA files.
COLLADA, true size          The same, in micrometers.
==========================  ===========================================================================

**File > Save Each Structure** (``Print Screen`` in the 3D view) writes one enlarged COLLADA file per finished
structure, ``Morphology-<ID>.dae``, to the same folder. It asks first and says how many files there will be.

One object above the cell states the scale in its name, for example ``RC1 180 (enlarged: 1 m = 1 um)``. In glTF files
that object also holds the scale: to change the size of the whole cell, change the scale of that object.

To open the mesh in Blender, choose **File > Import > glTF 2.0 (.glb/.gltf)**. X, Y and Z are those of the volume, with
Z up.

If you save while structures are still being meshed, Hamr says how many are finished and asks whether to save those.
After a stop it asks the same.

Windows can keep programs from creating files in Documents, Pictures and Desktop (**Controlled folder access**). When Hamr
says that Windows may be protecting the folder, save to a folder elsewhere, or allow Hamr in **Windows Security**, under
**Ransomware protection**. The meshing itself goes on without the report file.

Command line
------------

``Hamr.exe -s 180 -e RC1 -o C:\out -q`` meshes structure 180 of RC1, saves COLLADA files to ``C:\out`` and exits without
opening a window: ``BajajMultitest.dae`` with everything, and one ``Morphology-<ID>.dae`` per structure, all enlarged
(1 m = 1 µm). Without ``-q`` the window opens on the structures given.
``-q`` needs ``-s``, ``-e`` and ``-o``; only a ``--timings`` run may leave out ``-o``. When one is missing, or the cell or
its volume cannot be read, the run says why and ends with exit code 1. A run that has to leave something out (a structure
that was not found or could not be meshed, the registration correction, a file that could not be written) saves the rest,
says what is missing and ends with exit code 1 too. Slices that could not be meshed are in the report and do not change
the exit code.

=============================  ==========================================================
Option                         Meaning
=============================  ==========================================================
``-s``                         Structure IDs to mesh
``-e``                         Volume name (upper or lower case) or OData endpoint
``-b``                         Boundaries
``-xc``                        Mesh only the IDs given, not their children
``--invert-z``                 Invert Z
``-o``                         Output folder for the ``.dae`` files and the failed-slice report
``-q``                         Mesh, save and exit without a window
``-v``, ``-l``                 Trace to the console, trace to a log file
``--correction*``              Registration correction settings
``--stos-group``               Correction group the positions are in. Without it, the volume's own group
``--contour-simplify-*``       Contour simplification settings, in nm with a decimal point
``--timings``                  Print timings
``--odata-concurrent``         Number of simultaneous OData requests
=============================  ==========================================================

When slices could not be meshed, the status bar says how many and names the report file that lists them; the name is a
link that opens its folder with the file selected. A mesh made in the window writes it to your Downloads folder,
named like a saved mesh, for example ``RC1_180_failed_slices.txt``; the next mesh of the same cell replaces it. After
a stop it holds the failures of the finished structures only, and its last line says how many were finished. With
``-o``, and with ``-q``, the lists are ``bajajmultitest_failed_slices_<stamp>.txt`` and
``bajajmultitest_failed_slices.txt`` in the output folder, or in the working directory when ``-o`` is not given.
