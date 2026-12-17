# Identity.DataContext

This project contains the Entity Framework Core data context for the Identity Server, including user management, role-based access control, and resource permissions.

## Database Setup

### Prerequisites

- .NET 9.0 SDK
- SQL Server (local or remote)
- Entity Framework Core Tools

### Connection String

`appsettings.json` holds `IdentityConnection` with `${SQL_SERVER_HOST}`-style placeholders. Only the Identity apps fill
those in; `DesignTimeDbContextFactory` (what `dotnet ef` uses) does not, so the tools fail to connect unless the real
string is set. Set it for the shell that runs `dotnet ef`; an environment variable wins over a user secret:

```powershell
$env:ConnectionStrings__IdentityConnection = 'Server=<host>,<port>;Database=IdentityViking;User ID=<user>;Password=<password>;TrustServerCertificate=True'
```

Point it at a copy of the database, never production, while you work on a migration.

## Entity Framework Migrations

How to add, review, test and deploy a migration:
[Add an Identity migration](https://connectomes.pitt.edu/how-to/add-an-identity-migration.html). Every migration needs
its `.Designer.cs` (it carries the `[Migration]` attribute); without it EF never sees the migration.

`Test-Migration.ps1` (this folder) runs the how-to's test steps in one go on a throwaway SQL Server container: apply
every migration, revert the newest, apply it again, then `has-pending-model-changes`. It removes the container
afterwards. Needs Docker and `dotnet-ef`. A migration that moves data still needs rows to work on; test that by hand.

Test a migration with `scripts/Test-Migration.ps1` (needs Docker): it applies the migration, reverts it and applies it
again in a throwaway SQL Server container, with optional `-SeedSql` and `-CheckSql` files, then removes the container.

## Administrator Role Assignment

**Important:** The first user created in the system automatically becomes the administrator.

### How It Works

1. The system creates an "Admin" role during database initialization
2. When the first user registers through the application, they are automatically assigned the Admin role
3. This ensures there's always at least one administrator in the system
4. Subsequent users will need to be manually assigned roles by an administrator

### Default Data

The following data is seeded during database initialization:

- **Admin Role**: Created with ID `Special.Roles.AdminId`
- **Resource Types**: Resource, OrganizationalUnit, Group, Volume, SegmentationService, AnnotationServer
- **Standard Permissions**: Various permissions for different resource types
- **Everyone Group**: A default group that all users can be assigned to

## Development Notes

### Design-Time Context Factory

`DesignTimeDbContextFactory` lets the EF tools build the context. It reads `appsettings.json`, then user secrets, then
environment variables (the last one wins), and does not substitute `${...}` placeholders; see Connection String above.

### Model Configuration

The `ApplicationDbContext` includes extensive model configuration in the `OnModelCreating` method:

- Custom table relationships
- Composite keys
- Discriminators for inheritance
- Default data seeding

### Password Hashing

The context uses ASP.NET Core Identity's built-in password hashing for secure password storage.

## Troubleshooting

- **Connection string not found, or a login with `${SQL_SERVER_USER}` fails:** set `ConnectionStrings__IdentityConnection`
  (Connection String above).
- `dotnet ef migrations list` shows which migrations the tools see and which the database has applied.

## Security Considerations

- **Never commit connection strings with real credentials** to version control
- **Set the connection string in the environment** of the shell that runs `dotnet ef`, not in a file
- **Regularly backup your database** before applying migrations
- **Test migrations on a copy of production data** when possible

