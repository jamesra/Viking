###
SQL
###

All production databases are on an external SQL Server; no Viking stack runs SQL in production.

======================  ===============================================  =====================================
Consumer                Setting                                          Run env
======================  ===============================================  =====================================
Identity                ``SQL_SERVER_HOST``, ``SQL_SERVER_PORT``,         ``viking-identity``
                        ``SQL_SERVER_USER``, ``SQL_SERVER_PASSWORD``,
                        ``SQL_SERVER_IDENTITY_DB``,
                        ``SQL_SERVER_GRANTS_DB`` (the appsettings
                        build the two connection strings)
gRPC annotation         ``ConnectionStrings__AnnotationConnection``      ``viking-annotation``
Section correction      ``AnnotationConnections__<Database>``,            ``viking-corrections``
                        ``AnnotationConnectionTemplate`` (optional;
                        OData fallback otherwise)
IIS services            *VikingDatabaseConnection*,                      IIS application settings
                        *VikingApplicationServices*                      (:doc:`iis_legacy_services`)
======================  ===============================================  =====================================

Containers are Linux, so they use SQL logins, not Windows authentication; add
``TrustServerCertificate=True`` unless the SQL Server presents a trusted certificate. The SQL host
must be reachable from the web host (TCP 1433 by default). Identity waits up to
``SQL_WAIT_TIMEOUT_SECONDS`` (900) for SQL at start, for a database VM that boots later.

Local SQL (``local-sql``)
=========================

``stack.ps1 up viking-annotation`` with profile ``local-sql`` (or
``Start-AnnotationTestStack.ps1``) adds ``annotation-sql`` (SQL Server 2022 Developer, container
``viking-annotation-sql``, host port 1433, sa password ``MSSQL_SA_PASSWORD``) in a named Docker
volume. Point ``ConnectionStrings__AnnotationConnection`` at ``Server=annotation-sql,1433``. It is for
integration tests and development only. ``Start-AnnotationTestStack.ps1`` rebuilds its ``AnnotationTest`` database
from ``CreateUpdateDatabase.sql`` with seed rows before each run (``Reset-AnnotationTestDatabase.ps1``, see
``annotation_grpc.rst``). Schema: ``Servers/AnnotationDatabase/config-template/README.md``.

New volume databases
====================

``CreateUpdateDatabase.sql`` is run unedited; it takes everything as sqlcmd variables (in SSMS: Query > SQLCMD Mode and
``:setvar``). For a new volume, for example:

.. code-block:: none

   sqlcmd -S <server> -i CreateUpdateDatabase.sql -v DATABASE_NAME=RC3 DATABASE_DIRECTORY=C:\Databases\ XY_SCALE_NM=2.176 Z_SCALE_NM=70

- ``DATABASE_NAME`` is needed on every run, upgrades included.
- ``DATABASE_DIRECTORY`` (trailing slash; the files go in a subfolder named after the database) is needed only for a
  new database.
- ``XY_SCALE_NM`` (nm per mosaic pixel) and ``Z_SCALE_NM`` (section thickness in nm) become ``dbo.XYScale()`` and
  ``dbo.ZScale()``, which every area, volume and 3D distance uses, so there is no default. A database that already has
  the functions needs neither.
- A server without the ``security`` and ``Matlab`` logins also needs ``SECURITY_LOGIN_PASSWORD`` and
  ``MATLAB_LOGIN_PASSWORD``.

A missing variable stops the script before it runs anything.

Then give the new database the users, roles, role memberships and permissions of an existing volume's database on the
same server with ``CopyDatabaseUsersAndRoles.sql`` (same folder). It only reads the source:

.. code-block:: none

   sqlcmd -S <server> -E -I -b -i CopyDatabaseUsersAndRoles.sql -v SOURCE_DATABASE_NAME=RC1 DATABASE_NAME=RC3

It prints each statement it runs and lists what it could not copy (users whose login is not on this server, column
permissions, securables the new database lacks). It runs in one transaction, and refuses, changing nothing, when the
target already has users other than the ones ``CreateUpdateDatabase.sql`` makes, so swapped names cannot touch an
existing volume. Its test, ``tests/Test-CopyDatabaseUsersAndRoles.ps1``, runs it in a throwaway SQL Server container.

Backups
=======

There are **no automated backups yet**, for the external databases or the ``local-sql`` volume.
Until there are, take manual ``BACKUP DATABASE`` copies before migrations and upgrades, and keep
``<root>/Data/viking-identity/DataProtectionKeys`` with them.
