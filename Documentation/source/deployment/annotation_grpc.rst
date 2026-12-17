##########################
Annotation service (gRPC)
##########################

``viking-annotation`` runs ``Servers/GrpcAnnotationService/docker-compose.yml`` on the web host:
``grpc-annotation-service``, the annotation API Viking uses at ``VIKING_HOSTNAME_ANNOTATION``, and,
with profile ``local-sql``, a throwaway ``annotation-sql`` container.

Ports
=====

=================  ===========  ============================================================
Container          Host         Use
=================  ===========  ============================================================
443 (TLS)          5011         Viking, the tests and the proxy's ``VIKING_UPSTREAM_ANNOTATION``
                                (``GRPC_ANNOTATION_HTTPS_PORT``)
1433 (local-sql)   1433         ``ANNOTATION_SQL_HOST_PORT``
=================  ===========  ============================================================

Viking is .NET 4.8 and uses ``WinHttpHandler``, which cannot do unencrypted HTTP/2: its VikingXML
``Endpoint`` must be the HTTPS name (``https://annotation.<domain>/``).

TLS
===

``Program.cs`` loads ``SSL_CERT_PATH``/``SSL_KEY_PATH`` (``/certs/<TLS_CERT_NAME>/fullchain.pem`` and
``privkey.pem``) for port 443 through ``DockerTlsCertificate.TryLoad``. When the files are absent it
falls back to the image's self-signed localhost certificate, so a dev box without certificates still
starts. The container log says which one is in use. ``viking-certs`` restarts it after a renewal.

Configuration
=============

The run env (``deploy/examples/example.viking-annotation.run.env``) is also the container
environment; ASP.NET Core reads ``Section__Key`` as ``Section:Key``:

* ``ConnectionStrings__AnnotationConnection``: SQL auth (the Linux container has no Windows identity).
  Production points at the external annotation SQL Server (:doc:`sql`); ``local-sql`` uses
  ``Server=annotation-sql,1433``.
* ``VIKING_IDENTITY_URL`` (``host.env``, shared by every stack): the token issuer. A token from one issuer
  is a 401 against another.
* ``IdentityServer__ClientId`` and ``VIKING_ANNOTATION_CLIENT_SECRET``: introspection authenticates as
  Identity's API resource, so the client id is ``Viking.Annotation`` and the secret is viking-identity's
  ``IDENTITY_SERVER_API_SECRET``. Nothing is registered in the management site. Copy that value by hand into
  the host secrets.env (``Run/_host/secrets/secrets.env``) before ``stack.ps1 secrets new viking-annotation``,
  which would otherwise generate a random value Identity does not know.
* ``IdentityServer__AnnotationServerName`` (required): this server's name in Identity (its AnnotationServer
  resource, e.g. ``RC1``). Rights are enforced here: a read needs the token scope ``<name>.Read`` (or
  ``.Annotate``, ``.Review``, ``.admin``), a write (create, update, delete, merge, split) needs ``.Annotate``,
  ``.Review`` or ``.admin``. Identity issues a scope only to a user who holds that right on the server, and
  Viking and VikingAU ask for every right the user holds. A refused call is ``PermissionDenied`` and logged at
  Information. The server does not start without the setting.

One deployment per annotation database
======================================

``Servers/GrpcAnnotationService/scripts/Deploy-AnnotationGrpc.ps1`` deploys compose project
``viking-annotation-<database>`` with its own env file and port (``GRPC_ANNOTATION_ENV_FILE``,
``GRPC_ANNOTATION_HTTPS_PORT``). Each extra database needs its own
hostname and proxy upstream if it is reached through the proxy.

1. Preview. ``-WhatIf`` prints the project, ports and env file and starts nothing::

     .\Servers\GrpcAnnotationService\scripts\Deploy-AnnotationGrpc.ps1 -Database RC3 -SqlServer "<sql-host>,1433" -WhatIf

2. First run (same command without ``-WhatIf``). It creates the env file from
   ``Servers/GrpcAnnotationService/config-template/build/docker-env-template.txt`` with the database
   name (and ``-SqlServer``) filled in, then stops and lists the keys that still hold a
   ``REPLACE_WITH_`` placeholder. The file is ``D:\Docker\Builds\GrpcAnnotationService\<database>.env``
   unless ``-EnvFile`` names another; it must be outside the repo because it holds credentials.
   Fill in those keys and the Identity values (see Configuration above). ``-Environment``
   picks the Identity block: ``Test`` keeps the DevTest Identity Server; ``Production`` makes the
   identity.codepharm.net block active and lists its ``IdentityServer__ClientId`` and
   ``VIKING_ANNOTATION_CLIENT_SECRET`` among the keys to fill in. The script passes the env file's
   ``VIKING_IDENTITY_URL`` (unless host.env names an issuer) and ``VIKING_ANNOTATION_CLIENT_SECRET`` to compose.
3. Run the command again. It refuses to go on while a placeholder is left; otherwise it checks the
   configuration with ``docker compose config --quiet``, runs
   ``docker compose up -d --build grpc-annotation-service``, waits up to 120 s for ``GET /health`` to
   answer ``Viking annotation service: Healthy`` and prints the endpoint (``https://localhost:<port>/``).
   Re-running is safe.
4. ``-Status`` lists the deployed projects with their containers, then for each one a line such as
   ``Endpoint: https://localhost:5011/  Health: ready``. Health is ``ready`` when an HTTPS ``GET /health``
   (no token needed) answers ``Viking annotation service: Healthy``,
   ``not ready`` when the service runs but does not (still starting, its database is unreachable,
   or failing: check ``docker compose --project-name <project> logs grpc-annotation-service``), and
   ``stopped`` when it is not running. It only reads. ``-Database <database> -Remove`` runs ``down``
   (volumes are kept).
5. Production needs ``-Environment Production -ConfirmProduction``; without it the script refuses.
   ``-ConfirmProduction`` is a plain switch, so a Production run works under ``pwsh -NonInteractive``
   (``-Confirm`` would make every step prompt). ``-Environment`` defaults to ``Test``.
   The script also loads ``Run\_host\host.env`` under the Docker root (as ``stack.ps1`` does) and, when
   compose would still lack a token issuer, stops with one message naming it.

``-Port`` is the host HTTPS port, as in the Ports table; the service has no plain HTTP/h2c port.
Omitted, a running project keeps the port it publishes, and a new one gets the first free port from
5011 up (5019 and 5020, the test stack's ports, are skipped). A ``-Port`` that is already in use is refused. ``-SqlServer`` (a connection-string server such
as ``host,1433``) is used only when the env file is created; to change it later, edit the env file.
The script never changes the database schema or connects to the database.

Health
------

The service checks its own database connection, from inside the container, and reports it without a token in two
forms:

- ``GET /health`` answers ``200`` with ``Viking annotation service: Healthy`` when a connection to the database named
  in ``ConnectionStrings__AnnotationConnection`` opens, and ``503`` with ``Viking annotation service: Unhealthy`` when
  it does not. The reply names no server or database.
- The standard gRPC health service (``grpc.health.v1.Health``, ``Check`` and ``Watch``) answers ``SERVING`` or
  ``NOT_SERVING`` from the same check.

From the host (not checked by the improvement loop, which deploys no service)::

  curl -k https://localhost:5011/health

The deploy script waits for and reports this check, so it never needs the connection string.

Local test stack
================

``Servers/GrpcAnnotationService/scripts/Start-AnnotationTestStack.ps1 [-Build]`` starts the test stack on the dev box.
Run it before each test run; every run starts from the same data:

#. The DevTest Identity container (``identity-devtest``, ``https://host.docker.internal:5020``).
#. ``annotation-sql`` (profile ``local-sql``): the local SQL Server container ``viking-annotation-sql`` on port 1433,
   sa password from ``<DockerRoot>\Builds\AnnotationSql\.env`` (``-DockerRoot``, default ``NORNIR_DOCKER_USER_ROOT``
   or ``D:\Docker``; created from
   ``Servers/AnnotationDatabase/config-template/build/env-template.txt``).
#. ``Servers/AnnotationDatabase/scripts/Reset-AnnotationTestDatabase.ps1``: drops ``AnnotationTest``, builds it with
   ``Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql`` (the deploy script, so the tests see what deployed
   databases have; it checks that ``DBVersion`` reached the script's last step), and inserts the seed rows of
   ``test-seed.sql``: StructureType 1, Structure 1, and Location 1 on section 1 at mosaic (100, 200). It works only
   through ``docker exec`` into the container.
#. The gRPC service, image ``viking-annotation:test-stack`` (never ``:latest``, which the volumes run), recreated so it
   holds no connection to the dropped database. Its env file is written to
   ``%TEMP%\viking-annotation-test-stack.env``: ``Server=annotation-sql``, ``Database=AnnotationTest``, and the DevTest
   introspection client. A ``-GrpcEnvFile`` of your own must name the same server and database, or the script refuses
   to start.

The test stack's gRPC service listens on its own port, ``https://localhost:5019``, which no volume is given. Its
``docker-compose.test-identity.yml`` override sets ``TestStack__Enabled=true``, so the service answers
``GET /test-stack`` with ``{"testStack": true, "database": "<name>"}``; a production service maps no such route.
The integration tests (``Clients/WebAnnotationModel.gRPC.Tests``, ``gRPC_Tests``) read that marker before their first
call and fail with a "Refusing to run" message when it is missing or names a database outside
``GrpcServer:TestDatabases`` (only ``AnnotationTest``), so a test run cannot write to a volume. Never set
``TestStack__Enabled`` on a volume.

The test stack never uses the production annotation SQL server. Its two test databases are for people, not the
automated tests: ``Empty``, an empty database that can be dropped and recreated, and ``Test``, a full clone of RC1
refreshed rarely by James, which agents may read and write but never drop, wipe or recreate. Touch no other database
there, never RC1 or RC2.

The old root ``docker-compose.annotation-db.yml`` overlay is replaced by the ``local-sql`` profile; the
root ``docker-compose.yml`` now only includes the per-stack files.
