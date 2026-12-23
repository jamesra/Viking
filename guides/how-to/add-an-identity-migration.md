# Add an EF Core migration to Identity and test it locally

Change Identity's database schema (accounts, groups, volumes, grants, services) with a new Entity Framework Core
migration, and prove on a throwaway database that it applies, reverts and leaves the model in step.

Identity applies every new migration to the live database when its container starts. A migration that drops a column
or deletes rows takes people's access with it, and rolling the image back does not bring the rows back. So each
migration is run up and down here first, on a database nobody uses.

Read [Debug the Identity server locally](debug-the-identity-server-locally.md) first: this page uses its SQL Server
container and its way of starting the sign-in server.

## Which database

Identity has two databases, each with its own migrations:

| Context | Holds | Migrations folder (Viking `dev`) |
|---|---|---|
| `ApplicationDbContext` | Accounts, groups, organizations, volumes, annotation and segmentation services, grants, launch codes | `Servers/Identity.DataContext/Migrations` |
| `PersistedGrantDbContext` (Duende) | Tokens and signing keys | `Servers/IdentityServer/IdentityServerStandalone/Data/Migrations/IdentityServer/PersistedGrantDb` |

Almost every change is to `ApplicationDbContext`; this page covers that one. `PersistedGrantDbContext` belongs to
Duende IdentityServer and changes only when a Duende upgrade changes its store.

## Before you start

- The Viking `dev` checkout and the .NET 9 SDK ([Build and test from source](build-and-test-from-source.md)).
- The EF Core command-line tool:

  % check: skip needs a Windows shell with the .NET SDK

  ```powershell
  dotnet tool install --global dotnet-ef
  ```

  `dotnet ef --version` then prints its version. Version 10 of the tool works with Identity's EF Core 9. The tool
  manifest in `IdentityServerStandalone/.config` applies only inside that folder, not in `Identity.DataContext`.
- The local SQL Server container on `localhost,1433`
  ([Debug the Identity server locally, step 1](debug-the-identity-server-locally.md)).

## 1. Point the EF tool at a scratch database

The EF tool builds `ApplicationDbContext` through `DesignTimeDbContextFactory`. It reads the connection string
`IdentityConnection` from `appsettings.json`, then user secrets, then environment variables; the last one wins.
`appsettings.json` holds `${SQL_SERVER_HOST}`-style placeholders that the factory does not fill in, so set the whole
string in the environment, naming a database of your own:

% check: skip needs a Windows shell with the .NET SDK

```powershell
Set-Location Viking/Servers/Identity.DataContext
$pw = (Select-String '^MSSQL_SA_PASSWORD=(.+)$' D:\Docker\Builds\AnnotationSql\.env).Matches[0].Groups[1].Value
$env:ConnectionStrings__IdentityConnection = "Server=localhost,1433;Database=IdentityMigrationTest;User ID=sa;Password=$pw;MultipleActiveResultSets=true;TrustServerCertificate=True"
```

Run every command below from this folder, in this window.

> [!WARNING]
> Never point this variable at the production SQL Server. `dotnet ef database update` would apply your unreviewed
> migration to everyone's accounts and grants.

## 2. Bring the scratch database to the current schema

% check: skip needs the local SQL Server container

```powershell
dotnet ef database update
```

It builds the project, creates `IdentityMigrationTest` and applies every existing migration, ending with `Done.`.
Record the newest migration's name for later (`<previous>` below):

% check: skip needs the local SQL Server container

```powershell
dotnet ef migrations list
```

If your migration moves or deletes data, put a few rows in first, so its SQL has something to work on: start the
sign-in server and the management site against this database (on the
[debug page](debug-the-identity-server-locally.md), use `IdentityMigrationTest` as the database), register, and create
the groups, volumes and grants your migration touches.

## 3. Change the model

Change the entity classes in `Servers/Identity.Models` and their mapping in `ApplicationDbContext.OnModelCreating`.
Rows every database must have (resource types, roles, the permission list from `PermissionRegistry.SeedRows()`) are
seeded there with `HasData`, so adding one of those is a model change too.

## 4. Add the migration

% check: skip needs a Windows shell with the .NET SDK

```powershell
dotnet ef migrations add <Name>
```

Use a name that says what changes (`AddCollaboratorInvites`, `RemoveConnectomes`). It writes three files in
`Migrations`:

- `<timestamp>_<Name>.cs`: the `Up` and `Down` steps;
- `<timestamp>_<Name>.Designer.cs`: the model at that point, and the `[Migration]` attribute EF finds it by;
- `ApplicationDbContextModelSnapshot.cs`: the current model, updated.

Commit all three together. A migration file without its `.Designer.cs` has no `[Migration]` attribute, and EF never
applies it.

To throw a migration away before you push it: `dotnet ef database update <previous>`, then
`dotnet ef migrations remove`.

## 5. Read what it does

1. Open `<timestamp>_<Name>.cs`. Check that `Up` changes only what you meant, and that `Down` undoes it.
2. Data that must move (a column split in two, rows re-pointed) is your job: add `migrationBuilder.Sql(...)` in `Up`
   between the schema steps. EF only generates schema changes.
3. Put a `/// <summary>` on the class that says what the migration changes and what it deletes, and that `Down`
   restores the schema, not deleted rows (see `20261116221121_RemoveConnectomes.cs`). Operators read that comment
   before they deploy.
4. Read the SQL it will run:

   % check: skip needs a Windows shell with the .NET SDK

   ```powershell
   dotnet ef migrations script <previous> <Name> -o $env:TEMP\<Name>.sql
   ```

## 6. Apply it, revert it, apply it again

% check: skip needs the local SQL Server container

```powershell
dotnet ef database update
dotnet ef database update <previous>
dotnet ef database update
```

Each ends with `Done.`: `Applying migration '<timestamp>_<Name>'.`, then `Reverting migration ...`, then applying
again. After the last one, `dotnet ef migrations list` shows no `(Pending)`. If you put rows in at step 2, look at them
after each step: `Up` must keep what it should, and `Down` must leave a schema the previous code can run on.

## 7. Check the snapshot matches the model

% check: skip needs a Windows shell with the .NET SDK

```powershell
dotnet ef migrations has-pending-model-changes
```

Expect `No changes have been made to the model since the last migration.` Anything else means a model change has no
migration yet: go back to step 4.

### Steps 1, 6 and 7 in one command

For a migration that only changes the schema, `Test-Migration.ps1` runs the same checks on an empty database of its
own. It starts a throwaway SQL Server container, applies every migration, reverts the newest one, applies it again, runs
the check above, and removes the container, also when a step fails. It needs Docker and the `dotnet-ef` tool.

% check: skip needs Docker and the dotnet-ef tool

```powershell
pwsh Viking/Servers/Identity.DataContext/Test-Migration.ps1
```

It ends with `PASSED: <newest migration> applies, reverts and applies again; the model has no changes without a
migration.` and exits 1, naming the failed step, otherwise. It starts with no rows, so a migration that moves or deletes
data still needs steps 2 and 6 by hand.

## 8. Run the Identity tests and the sign-in server

1. Run the Identity tests ([Run the servers locally, step 3](run-the-servers-locally.md)).
   They build their databases from the model (`EnsureCreated`), not from migrations, so they test your model change
   but not your migration. Steps 6 and 7 test the migration.
2. Start the sign-in server against `IdentityMigrationTest`
   ([Debug the Identity server locally, step 5](debug-the-identity-server-locally.md)). At start
   it runs `Database.Migrate()` on both contexts, as the container does in production. Expect `Starting
   IdentityServer` and no `Fatal` line, then use the feature in the management site.

## 9. Clean up and hand over

1. Drop the scratch database:

   % check: skip needs the local SQL Server container

   ```powershell
   dotnet ef database drop --force
   ```

2. Commit the three migration files with the model change, on `dev`.
3. The person who runs your server deploys it, backing up both databases before the container starts and
   migrates.

## Troubleshooting

| Message | Cause | Fix |
|---|---|---|
| `Could not execute because the specified command or file was not found.` after `dotnet ef` | The EF tool is not installed. | Install it (Before you start). |
| `A network-related or instance-specific error occurred while establishing a connection to SQL Server.` | The SQL container is not running, or `ConnectionStrings__IdentityConnection` is not set in this window, so the `${SQL_SERVER_HOST}` placeholder is used as the server name. | `docker ps`, then step 1 again. |
| `Pending status not shown. Unable to determine which migrations have been applied.` | `migrations list` could not reach the database. | As above. |
| `The migration '<name>' has already been applied to the database. Revert it and try again.` | `migrations remove` on a migration your scratch database has. | `dotnet ef database update <previous>` first. |
| `Changes have been made to the model since the last migration. Add a new migration.` | A model change has no migration. | Step 4. |
| `Invalid column name '<column>'` when the sign-in server starts | The database is behind or ahead of the code: a migration was not applied, or `Down` left a column the code no longer has. | `dotnet ef migrations list`, then step 6. |
