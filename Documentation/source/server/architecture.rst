
############
Architecture
############

This page describes the components (projects) in the Viking repository on the ``dev`` branch and how they depend on
each other. For the containers and hosts they run in (website, Identity, tile storage, analysis tools), see the
architecture pages at https://connectomes.pitt.edu/.

`The Viking source is available on Github`_.

Solutions
---------

``Everything.sln`` holds every maintained project. The smaller solutions build one part:

================================================  ==================================================================
Solution                                          Builds
================================================  ==================================================================
``Everything.sln``                                Every maintained project, clients, servers, libraries and tests.
``Clients/Viking.sln``                            The Viking client and its libraries.
``Clients/Viewer.sln``                            MonogameTestbed, Hamr, the mesh and geometry libraries, and Bifrost.
``Servers/GrpcAnnotationService.sln``             The gRPC annotation service and what it references.
``Servers/IdentityServer/IdentityServer.sln``     The Identity issuer, Web API and management site.
``Servers/Connectome Project.sln``                The IIS services (OData, DataExport), Neo4j and shared libraries.
``gRPC.sln``                                      ConnectomeDataModelCore (and its tests) and the architecture tests.
================================================  ==================================================================

Client projects target ``net48;net10.0-windows``. The client people use today is the WCF client, built from
Viking-Net4.8; ``dev`` holds the gRPC client.

Clients
-------

**Viking:** The annotation viewer: Windows Forms with MonoGame (``Monographics`` on net10.0,
``MonographicsNet48`` on net48, both from ``MonogameXNAGraphicsShared``). On ``dev`` it reads and writes annotations
over gRPC (``WebAnnotationModel.gRPC``). It is built in layers:

* ``Viking`` → ``VikingCore``, ``WebAnnotation``, ``LocalBookmarks``, ``Measurement``.
* ``VikingCore`` → ``VolumeModel``, ``Viking.Scene``, ``Viking.Input``, ``Viking.Tokens``, ``Viking.UI.WPF``,
  ``Viking.SectionCorrectionClient``, ``VikingXNAWinForms``.

**Jotunn:** A WPF viewer (net10.0-windows, installed with Velopack). It references ``WebAnnotation``,
``WebAnnotationWPFControls``, ``Viking.Scene``, ``Viking.UI.WPF``, ``Viking.Tokens``, ``JotunnUICommon``,
``JotunnUIControls``, ``VolumeView`` and ``VolumeViewModel``.

**MonogameTestbed:** A WPF and MonoGame test bed (net10.0-windows) for the geometry and mesh code: it exercises 
``MorphologyMesh``, ``Geometry`` and ``ColladaIO`` on annotation contours (BajajTest steps through one slice at a time), with tests in ``MonogameTestbedTests``.

**Hamr:** A WPF app (net10.0-windows) that hosts MonoGame, meshes structures from the annotation database and exports
COLLADA. The backend is ``Hamr.Core`` (UI-free, also used for headless runs), with tests in ``HamrTests``.

**Bifrost:** ``BifrostWpfControlLibrary`` (WPF controls, net48) is in ``Everything.sln``; ``EKUserInterface`` and 
``EKUserInterfaceLibrary`` (net48) build only from ``Clients/Viewer.sln``.

**VikingAU:** A command-line tool that recomputes stored volume positions and moves annotations to rebuilt mosaics.

Libraries shared by the clients:

* **VolumeModel:** loads a volume's sections and transforms and presents them as one volume.
* **WebAnnotationModel** and **WebAnnotationModel.gRPC:** the annotation model and its gRPC store.
* **WebAnnotationViewModels**, **WebAnnotationWPFControls:** view models and WPF controls for annotations.
* **Viking.Scene**, **Viking.Input**, **Viking.UI.WPF**, **Viking.Tokens:** scene, input, WPF UI and sign-in tokens.
* **Viking.SectionCorrectionClient:** reads published section corrections from the correction service.
* **Viking.Annotation.Geometry**, **Viking.Annotation.Mapping:** annotation shapes and their mosaic/volume mapping.
* **Common:** shared client utilities.

Servers
-------

**GrpcAnnotationService:** authenticated read/write access to an annotation database over gRPC. References
``ConnectomeDataModelCore``, ``AnnotationServiceTypes.gRPC`` and ``GeometryOGCMapper``.

**GrpcSectionCorrectionService:** builds and serves section corrections. References ``SectionCorrection`` and
``SectionCorrectionBuilder``, which uses ``ConnectomeDataModelCore`` and ``AnnotationVizLibODataClient``.

**ConnectomeODataV4:** anonymous read-only OData v4 access to annotation databases, hosted on IIS. Still net48, on
``ConnectomeDataModel`` (EF6), ``VikingWebAppSettings`` and ``AnnotationVizLib``.

**DataExport:** exports morphology, networks and motifs as files, hosted on IIS (net9.0). It reads annotations
through OData (``AnnotationVizLibODataClient``), not SQL, and corrections from the correction service
(``SectionCorrection``, ``Viking.SectionCorrectionClient``).

**Identity:** ``IdentityServer`` (issuer, Web API, management site) with ``Identity.Models`` and
``Identity.DataContext``.

**Neo4JGenerator**, **Neo4JService:** build a Neo4j graph database from annotations, and a web service that queries
it. They are in the solution but not deployed.

The WCF annotation service is built and deployed from Viking-Net4.8 only. The segmentation server lives in
Sam2Trainer.

Libraries
---------

Shared by clients and servers:

* **Geometry.Core**, **Geometry:** computational geometry and the transform math that maps tiles and annotations into
  volume space (netstandard2.0; ``Geometry`` → ``GraphLib``, ``RTree``, ``Utils``).
* **AnnotationInterfaces**, **UnitsAndScale**, **SIMeasurement:** annotation interfaces, units and measurement.
* **AnnotationVizLib**, **AnnotationVizLibODataClient**, **ODataClient:** analysis of annotations and their OData
  readers.
* **MorphologyMesh**, **ColladaIO**, **Triangle** (and its extensions), **MIConvexHullExtensions:** meshes from
  annotation contours and their export.
* **SqlGeometry** libraries, **SqlServerTypesLoader**, **GeometryOGCMapper:** SQL geometry handling and conversion.
* **GraphLib**, **RTree**, **Utils:** graphs, spatial index and utilities.
* The generated gRPC contract libraries (``*.gRPC``) built from the ``gRPC_Protos`` submodule.


.. _The Viking source is available on Github: https://github.com/jamesra/Viking
