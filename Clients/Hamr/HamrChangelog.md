# Hamr changelog

<!--
Installed beside Hamr.exe; Hamr shows it from Help > Change Log, and once the first time each version starts.
How to write it: .cursor/rules/user-changelog.mdc. The newest heading is <Version> in Clients/Hamr/Hamr/Hamr.csproj
(HamrChangelogTests checks this). The file was started with 0.6.0; versions before 0.4.0 are not listed.
-->

## 0.6.1 — 2026-12-28 (Hamr Test)

* **Better branches.** Where a branch leaves a process sideways, the outline is now divided between the branches, in proportion to their sizes, and each part leads into its own branch. Many such places used to fail or shrink to a thin neck.
* **Fix: open branch ends.** A branch that ended where its neighbour went on was left open. Every end is now closed.
* **Fix: twisted tubes.** Between two circles far apart sideways, the surface could cut through itself.
* **Branches from long outlines start beside the branch.** A small branch on a long drawn outline used to leave from the outline's far end. It now leaves from the edge next to it.
* **Fix: small gaps.** Where two outlines cross, a slice could be left with a gap of a few triangles and was reported as failed.
* **Fix: outlines with holes.** The surfaces above and below such an outline did not always join.
* **One tube where a link passes over an annotation.** When the annotation between is linked to both ends, the longer link is no longer meshed as a second tube inside the first.
* **Saving starts in Downloads.** **Save Mesh** opens in your Downloads folder instead of `Documents\Morphology`, which Windows can keep Hamr from writing to. The list of slices that could not be meshed goes there too, and so does **Save Each Structure** until you save a mesh to another folder.
* **Turn about any point.** Press `P` with the cursor on the mesh, and every turn then pivots about that point, so a branch at the edge of the view stays in place as it turns. Press `P` again or `Esc` to let it go; it also lets go when the point leaves the view, when you zoom far out, or when you reset the camera. The status bar says while it is set. This is the `P` key of SBFSEM-pytools.
* **A new icon.** Hamr now has its own icon: a feather from Freyja's feather cloak, which turns its wearer into a falcon. In Old Norse the cloak is a *fjaðrhamr*, and *hamr* means a shape that can be put on.

## 0.6.0 — 2026-12-24

The first signed release. Hamr builds 3D meshes of cells and their child structures from Viking annotations.

* **New mouse controls.** The 3D view now moves as it does in SBFSEM-pytools and ChimeraX. Drag with the left button to turn the mesh, and with the middle or right button to move it sideways. The wheel zooms toward the cursor. A left click still selects a slice, and a right click still opens its menu.
* **The mesh turns in any direction.** A drag no longer stops at straight up or straight down, and it turns the mesh around the middle of the view. Hold **Shift** to roll, **Ctrl** to tip it up and down only, or **Alt** to turn it left and right only.
* **Calmer camera.** The wheel moves less per notch, and turns and moves glide to a stop. The speeds are under **File > Settings**.
* **A middle click no longer resets the camera.** Use **Reset Camera** in the panel, or press `F` in the 3D view.
* **Change log.** This window is under **Help > Change Log**, and opens once when a new version first starts.

## 0.5.0 — 2026-12-24 (Hamr Test)

* **Missing corrections are named.** **Details** lists the sections that the registration correction does not reach. An outline there can jump against its neighbours.
* **Hamr says what it left out.** A structure it could not find or mesh, or a file it could not write, is now reported. A run with `-q` then ends with exit code 1.
* **Fix: another cell was meshed.** With no volume or structure given, Hamr used to mesh RC1 180 without saying so. It now says what is missing.
* **Fix: small slanted tubes.** Some very small structures came out inside out.
* **Print Screen asks first.** In the 3D view it saves one file per structure. It now says how many files there will be and where they go.
* **Fix: memory after meshing again.** Meshing several cells in one window now gives back the graphics memory of the earlier ones.

## 0.4.0 — 2026-12-24 (Hamr Test)

* **Stop button.** **Mesh** turns into **Stop** while a cell loads or meshes. Finished structures stay and can be saved.
* **Fewer holes.** The tube between two circles that lie far apart is now closed.
* **The same cell always gives the same mesh.** The result no longer depends on which slices finish first.
* **Reset Camera fills the view.** Long or slanted cells used to look small in the window.
* **Sharp 3D view on scaled displays.** At 150 %, for example, the view is no longer stretched.
* **Plain error messages.** When a volume cannot be read, Hamr says what happened and what to do next.
* **Fix: decimal comma.** `12,5` in a contour setting was read as 125. Hamr now asks for a decimal point.
