####################
Client architecture
####################

*Explanation.* How the client's projects depend on each other, and the rules that keep them that way. This is the
component level of the C4 model (Brown, *The C4 model*, https://c4model.com). The system and container levels are on
the umbrella site, https://connectomes.pitt.edu/.

Layers
======

The client projects form layers. A project references only projects in its own layer or below it; the figure shows
the layers that matter for the rules below, and each arrow is a ``ProjectReference`` in the ``.csproj`` of the
project it starts from.

.. figure:: architecture.svg
   :alt: Seven boxes from top to bottom: Viking.exe, WebAnnotation, WebAnnotationModel, VikingCore (NGVV), VolumeModel, Geometry and Geometry.Core, with an arrow from each project to each project it references.
   :width: 100%
   :align: center

   Direct project references between the layers, top to bottom. Other projects (for example the WPF controls and
   the gRPC clients) sit beside these and are left out.

* **Viking.exe** (``Clients/Viking/Viking``) is the application. It is the top layer; no library references it.
* **WebAnnotation** (``Clients/Viking/WebAnnotation``) draws and edits annotations in the viewer. It builds on the
  annotation data model, the viewer core, the volume model and geometry.
* **WebAnnotationModel** (``Clients/WebAnnotationModel``) holds annotation objects and their server calls. It builds on
  the viewer core and geometry.
* **VikingCore** (``Clients/Viking/NGVV/VikingCore.csproj``, the NGVV viewer core) holds the viewer's settings, sections
  and tile handling. It builds on the volume model and geometry.
* **VolumeModel** (``Clients/VolumeModel``) describes volumes, sections and their transforms. It builds on geometry.
* **Geometry** and **Geometry.Core** (``Geometry``, ``Geometry.Core``) are the shapes, meshes and transforms; Geometry
  builds on Geometry.Core.

Dependency rules
================

``Clients/VikingArchitectureTests`` (``LayerRules.cs``) checks these rules, one test each, with the other client tests.
A rule never has a silent exemption: a violation is fixed, or decided in a decision record that the exemption cites.

* ``ProjectReferences_have_no_cycles``: no reference cycle between projects, since a cycle has no build order.
* ``No_library_references_Viking_exe``: Viking.exe is the top layer; only test projects may reference it.
* ``No_library_references_a_test_project``: shipped code does not carry test code or test frameworks.
* ``Core_libraries_reach_no_UI_MonoGame_or_Viking_project``: Geometry.Core, Geometry and VolumeModel reach no UI,
  MonoGame, test, application or Viking viewer project through their references.
* ``Core_library_types_use_no_UI_MonoGame_or_Viking_viewer_namespace``: the same rule on the types of those three
  assemblies, so a direct assembly reference or a stray ``using`` is also caught.
* ``Only_Viking_exe_and_tests_reference_the_extensions_and_they_do_not_reference_each_other``: the WebAnnotation and
  Measurement extensions are referenced only by Viking.exe and test projects, and neither reaches the other.

Run them with ``dotnet test Clients/VikingArchitectureTests``.

Decisions
=========

The decisions behind the design are in the :doc:`decision records <../decisions/index>`.
