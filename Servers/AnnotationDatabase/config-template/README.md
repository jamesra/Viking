# Annotation SQL (local test database)

Templates for a throwaway SQL Server used by gRPC annotation integration tests.
Do **not** commit filled-in copies. Real env files live under `D:\Docker\Builds\`.

Production SQL is external (see `Documentation/source/deployment/sql.rst`); this container is the
`local-sql` profile of the `viking-annotation` stack and has no backups.

## Workflow

1. Create `D:\Docker\Builds\AnnotationSql\` if needed.
2. Copy **config-template/build/env-template.txt** to
   **D:\Docker\Builds\AnnotationSql\.env** and set `MSSQL_SA_PASSWORD`.
3. Start the stack (preferred):

   ```powershell
   .\Servers\GrpcAnnotationService\scripts\Start-AnnotationTestStack.ps1
   ```

   Or manually (compose project `viking-annotation-test`, not the production stack key `viking-annotation`, with
   profile `local-sql`; the script also sets the stack variables stack.ps1 normally exports):

   ```powershell
   docker compose -p viking-annotation-test --env-file D:/Docker/Builds/AnnotationSql/.env `
     -f Servers/GrpcAnnotationService/docker-compose.yml --profile local-sql `
     up --build -d annotation-sql grpc-annotation-service
   ```

4. Reset `AnnotationTest` (the script does this on every start): drop it, build it from
   `Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql` and insert the seed rows of `scripts/test-seed.sql`:

   ```powershell
   .\Servers\AnnotationDatabase\scripts\Reset-AnnotationTestDatabase.ps1
   ```

   `Apply-MinimalSchema.ps1` (`minimal-schema.sql`, a smaller copy of the schema) is still there for the SQL unit
   tests in `scripts/tests`.

## SA password requirements

SQL Server rejects weak SA passwords. Use at least 8 characters with upper,
lower, digit, and symbol. Example shape (change it): `AnnotationT3st!SaPass`.

## Schema application

### Option A — Minimal schema (recommended for gRPC smoke tests)

`Servers/AnnotationDatabase/scripts/minimal-schema.sql` creates just enough
tables for CRUD smoke tests:

- `StructureType`, `Structure`, `Location`, `LocationLink`, `StructureLink`
- `DeletedLocations`, `PermittedStructureLink`

It skips SSDT extras (spatial indexes, morphology UDFs, `StructureSpatialCache`
triggers, stored procedures). Geometry columns use SQL Server `geometry` so
EF Core + NetTopologySuite still work.

SQL tests are in `Servers/AnnotationDatabase/scripts/tests/`; each file's header gives its
`sqlcmd` run command and the database it needs. Most run on the minimal schema; the function
tests (`ufn*`, `WeightedStructureCentroids`) and the procedure tests `ApproximateStructureLocation`,
`ApproximateStructureLocations`, `SelectChildStructureCenters3D`, `SelectStructureCenter3D` and
`SelectNearestParentAttachCandidatesForLocations` need the database built by
`CreateUpdateDatabase.sql`, because the minimal schema lacks those objects. Each test rolls back everything it adds,
or only reads.

### Option B — Full AnnotationDatabase SSDT / sqlproj

`Servers/AnnotationDatabase/AnnotationDatabase.sqlproj` is the full SSDT project
(Sql150). Building/publishing needs Visual Studio SQL Server Data Tools (or
`SqlPackage` + a built `.dacpac`). From Visual Studio: Build the project, then
Publish to `localhost,1433` / database `AnnotationTest` with SA credentials.

Full publish is heavier and not automated by the start script yet.

### Option C — EF Core EnsureCreated

`ConnectomeDataModelCore` is a reverse-engineered model (computed geometry
columns, views, keyless `StructureLink`). `EnsureCreated` / migrations are not
a supported deploy path for this database.

## Connection strings

| Caller | Server host | Notes |
|--------|-------------|-------|
| Host-side tools / tests hitting SQL directly | `localhost,1433` | Port published by compose |
| `grpc-annotation-service` in compose | `annotation-sql,1433` | Set in the gRPC env file (below), not injected |
| Other containers on the host network | `host.docker.internal,1433` | When SQL is only published on the host |

`Start-AnnotationTestStack.ps1` writes the gRPC env file itself (`%TEMP%\viking-annotation-test-stack.env`), with
`Server=annotation-sql,1433;Database=AnnotationTest` and the SA password from the AnnotationSql `.env`. A `-GrpcEnvFile`
of your own must name the same server and database; the script refuses any other.
