
#######################
PermittedStructureLinks
#######################

Source: ``gRPC_Protos/Annotation/PermittedStructureLinks.proto``

Package: ``Viking.AnnotationServiceTypes.gRPC.V1``

Host: GrpcAnnotationService

Schema rules for which structure types may be linked. ``AnnotateStructures.CreateStructureLink``, and ``AnnotateStructures.UpdateLinks`` for the links it inserts, refuse a link whose types are not permitted with ``FAILED_PRECONDITION``. A row (source type, target type) allows links from a structure of the source type to one of the target type; a row with ``bidirectional`` set also allows the reverse. Types match exactly: a row for a parent type does not cover its child types. Links already stored are not checked (decision record :doc:`../../decisions/0004-enforce-permitted-structure-links`). The row shape is ``PermittedStructureLink`` on :doc:`shared-types`: ``source_type_id``, ``target_type_id``, and ``bidirectional``.

RPCs
====

.. list-table::
   :header-rows: 1
   :widths: 36 64

   * - RPC
     - Behavior
   * - ``GetPermittedStructureLinks``
     - Every rule. Clients load this with the structure types.
   * - ``CreatePermittedStructureLink``
     - Inserts one rule and returns the stored row.
   * - ``UpdatePermittedStructureLinks``
     - Applies a batch. Each change has a ``DBAction`` (``INSERT``, ``UPDATE``, or ``DELETE``) and the ``PermittedStructureLink``. Each response repeats the action, ``Sucess`` (the proto spells it that way), and the stored row when there is one.

``bidirectional`` true means the editor may create the link in either direction. The stored rule is still one row.
