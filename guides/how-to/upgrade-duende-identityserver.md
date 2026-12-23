# Upgrade Duende IdentityServer and migrate the grants database

Move Identity to a newer Duende IdentityServer release, and add the grants-database migration when the new release
changes its tables.

Identity is built on Duende IdentityServer. Duende's packages also define the tables of the grants database (the
`PersistedGrantDbContext`: tokens, signing keys, sessions). When a Duende release changes those tables, Identity
needs a new migration, and the container applies it to the live grants database at start. A wrong or missing
migration stops sign-in for everyone. This page is for the developer making the change; the operator deploys it.

Read first: [Debug the Identity server locally](debug-the-identity-server-locally.md) (this page uses its `.env`
file) and [Add an EF Core migration to Identity](add-an-identity-migration.md) (the same steps for the other
database).

## Which kind of upgrade

| Upgrade | What changes | Example |
|---|---|---|
| Patch or minor in the same major (7.3 to 7.4) | Package versions. The grants tables usually stay the same; step 4 tells. | 7.3 to 7.4.15: builds unchanged, no grants change. |
| Major (7 to 8) | Package versions, the .NET version, and Duende's interfaces. | 8.0 needs .NET 10 and EF Core 10, and adds a `CancellationToken` to the store and validator interfaces Identity implements (`IClientStore`, `IResourceStore`, `IExtensionGrantValidator`, `ICustomTokenRequestValidator`, `ISigningKeyStore`, `IKeyManager`). |

Read Duende's release notes and, for a major, its upgrade guide for the target version
([Duende's IdentityServer upgrade guides](https://docs.duendesoftware.com/identityserver/upgrades/)) before you start. They list schema and data changes
that the generated migration does not show.

## 1. Find every Duende package

From the Viking checkout on `dev`:

% check: skip needs the Viking checkout

```powershell
git -C Viking grep -n "Duende\." -- "Servers/*.csproj"
```

The `Duende.IdentityServer*` packages appear in `Identity.Configuration`, `IdentityServerStandalone`,
`Viking.Identity.Server.Extensions`, `Viking.Identity.Server.WebManagement` and `DevTest`. Give them all the same
version: the three apps share the grants and Identity databases, and two versions of the same store in one container
is asking for trouble. `Duende.AspNetCore.Authentication.OAuth2Introspection` has its own version numbers; upgrade it
on its own. The gRPC annotation server (`GrpcAnnotationService`) uses it too, so step 1 also lists that project.

## 2. Change the versions

In each file from step 1, change `Version="<old>"` to `Version="<new>"` on every `Duende.IdentityServer*` line. For a
major that needs a newer .NET, change `<TargetFramework>` in those projects and in `Identity.DataContext` and
`Identity.Models`, the `Microsoft.EntityFrameworkCore*` and `Microsoft.AspNetCore.*` packages to the matching major,
and the base images in `Servers/IdentityServer.Dockerfile`.

## 3. Build and fix

% check: skip needs a Windows shell with the .NET SDK

```powershell
Set-Location Viking/Servers/IdentityServer/IdentityServerStandalone
dotnet build
```

Fix each error the new interfaces cause, then build `Viking.Identity.Server.WebManagement` and
`Viking.Identity.Server.WebApi` the same way. `SigningKeyRecovery.cs` (Identity.Configuration) uses Duende's signing
key store directly; check it against the release notes even when it compiles.

## 4. See whether the grants tables changed

The EF tool builds the sign-in server's host to get the context, so it needs the local settings of
[Debug the Identity server locally, step 3](debug-the-identity-server-locally.md) (the `.env` file; no database is
contacted here) and `Development`:

% check: skip needs a Windows shell with the .NET SDK

```powershell
Set-Location Viking/Servers/IdentityServer/IdentityServerStandalone
dotnet tool restore
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet ef migrations has-pending-model-changes -c PersistedGrantDbContext
```

`dotnet tool restore` installs the EF tool version pinned in this folder's `.config/dotnet-tools.json`. The tool
prints a `Microsoft.Extensions.Hosting.HostAbortedException: The host was aborted.` stack trace, ending at
`Program.Main`: that is how it stops the host once it has the context, not an error. The answer is the line after
it:

- `No changes have been made to the model since the last migration.`: no grants migration. Go to step 6.
- `Changes have been made to the model since the last migration. Add a new migration.`: step 5.

## 5. Add the grants migration

Name it after the Duende version, like the existing `UpdateToDuende_v7_0`:

% check: skip needs a Windows shell with the .NET SDK

```powershell
dotnet ef migrations add UpdateToDuende_v<major>_<minor> -c PersistedGrantDbContext -o Data/Migrations/IdentityServer/PersistedGrantDb
```

It writes `<timestamp>_UpdateToDuende_v<major>_<minor>.cs` and `.Designer.cs` and updates
`PersistedGrantDbContextModelSnapshot.cs` in that folder. Commit all three together.

Then, as in [Add an EF Core migration to Identity](add-an-identity-migration.md), steps 5 and 6:

1. Read `Up` and `Down`. Add any data step Duende's upgrade guide names (`migrationBuilder.Sql(...)`), and a
   `/// <summary>` that says what the migration changes and deletes.
2. Apply it, revert it and apply it again on a throwaway database. Point the grants connection at one first; the
   environment variable beats the `.env` file and `appsettings.json`:

   % check: skip needs the local SQL Server container

   ```powershell
   $pw = (Select-String '^MSSQL_SA_PASSWORD=(.+)$' D:\Docker\Builds\AnnotationSql\.env).Matches[0].Groups[1].Value
   $env:ConnectionStrings__PersistedGrantConnection = "Server=localhost,1433;Database=GrantsMigrationTest;User ID=sa;Password=$pw;MultipleActiveResultSets=true;TrustServerCertificate=True"
   dotnet ef database update -c PersistedGrantDbContext
   dotnet ef database update <previous> -c PersistedGrantDbContext
   dotnet ef database update -c PersistedGrantDbContext
   dotnet ef database drop -c PersistedGrantDbContext --force
   ```

   `<previous>` is the newest migration before yours (`dotnet ef migrations list -c PersistedGrantDbContext`).
3. Run `has-pending-model-changes` (step 4) again: it must report no changes.

## 6. Test

1. Run the Identity tests ([Run the servers locally, step 3](run-the-servers-locally.md)).
2. Start the three apps locally ([Debug the Identity server locally, step 5](debug-the-identity-server-locally.md)).
   The sign-in server migrates both databases at start. Expect `Starting IdentityServer` and no `Fatal` line.
3. Sign in to the management site, then sign in from a client (a Viking build pointed at the local Identity, or the
   checks on the debug page). Tokens and signing keys are what the grants database holds; a sign-in proves them.

## 7. Commit and hand over

Commit the package changes, the code fixes and the migration files on `dev`, in one commit that names the old and new
Duende versions and whether the grants database migrates. The operator deploys it, backing up the grants database
and the data-protection keys before the container starts.

After the deploy, the grants database's `__EFMigrationsHistory` lists the new migration, and the log has no
`Deleting IdentityServer signing key`.

## Troubleshooting

| Message | Cause | Fix |
|---|---|---|
| `Unable to create a 'DbContext' of type 'PersistedGrantDbContext'.` after `An error occurred while accessing the Microsoft.Extensions.Hosting services. ... The entry point exited without ever building an IHost.` | The sign-in server stopped while starting, usually on a `${NAME}` with no value. | Create the `.env` file and set `ASPNETCORE_ENVIRONMENT` (step 4). |
| `No value found for configuration variable ...` | A `${NAME}` in `appsettings*.json` has no value. | Add `NAME=` to `.env` ([debug page, step 3](debug-the-identity-server-locally.md)). |
| `The Entity Framework tools version '<x>' is older than that of the runtime '<y>'.` | The pinned tool is older than the EF Core runtime. | Harmless within a major. For a new major: `dotnet tool update dotnet-ef --version <major>.*` in that folder, and commit the manifest. |
| `error CS0535: '<class>' does not implement interface member '<interface>.<method>(..., CancellationToken)'` | A Duende major changed the interface. | Add the parameter and pass it on (step 3). |
| `You do not have a valid license key for the Duende software.` in the log | The sign-in server did not load the license. It reads `DUENDE_KEY_PATH` if that file exists, else `/app/Duende_License.key`, and logs which. | Read the start-up log: `Duende license key read from <path>`, or `No Duende license key found (...)` naming the paths it tried. Put the key at one of them. |
| `Invalid column name '<column>'` at start | The grants database is behind the code: a migration was not applied or not committed. | `dotnet ef migrations list -c PersistedGrantDbContext`; commit the missing files. |
