IdentityManager AspNetIdentity
===========================================
[![Gitter](https://badges.gitter.im/Join Chat.svg)](https://gitter.im/IdentityManager/IdentityManager?utm_source=badge&utm_medium=badge&utm_campaign=pr-badge&utm_content=badge)

## Overview ##

IdentityManager AspNetIdentity is an IdentityManagerService implementation for IdentityManager that uses ASP.NET Identity as the identity management system. In other words, you're using IdentityManager and you want to use ASP.NET Identity as your database for users, then this is the project you're looking for.

More details can be found on the [IdentityManager wiki](https://github.com/IdentityManager/IdentityManager/wiki).

---

## Configuration and Secrets Management

**Important**: This solution uses .NET User Secrets to store sensitive configuration data like database connection strings with credentials. These secrets are stored outside the repository and are automatically ignored by git.

### User Secrets Overview

User secrets are stored in user-specific directories:
- **Windows**: `%APPDATA%\Microsoft\UserSecrets\<UserSecretsId>\secrets.json`
- **Linux/Mac**: `~/.microsoft/usersecrets/<UserSecretsId>/secrets.json`

### Projects Using User Secrets

The following projects are configured to use user secrets. Precedence, lowest to highest: appsettings files, user
secrets, then environment variables (the shell, the container, and the `.env`, `.env.<ASPNETCORE_ENVIRONMENT>`,
`.env.<HOSTING_ENVIRONMENT>` files, which never replace a variable the shell already set). So a value in `.env` or
the shell wins over a leftover user secret.

#### 1. IdentityServerStandalone
- **User Secrets ID**: `330c09e3-6f93-4770-9ebc-69a8329329a3`
- **Required Secrets**:
  - `ConnectionStrings:IdentityConnection` - Database connection string with credentials
  - `ConnectionStrings:PersistedGrantConnection` - Persisted grants database connection string

```bash
cd IdentityServerStandalone
dotnet user-secrets set "ConnectionStrings:IdentityConnection" "Server=YourServer;Database=IdentityViking;Trusted_Connection=False;User ID=YourUser;Password=YourPassword;MultipleActiveResultSets=true;TrustServerCertificate=True"
```

#### 2. Viking.Identity.Server.WebApi
- **User Secrets ID**: `aspnet-Viking.Identity.Server.WebApi-489B09E1-41D8-42F9-9F75-CD8530619CD5`
- **Required Secrets**:
  - `ConnectionStrings:IdentityConnection` - Database connection string with credentials
  - `VikingIdentityServerOptions:Secret` - Identity Server client secret

```bash
cd Viking.Identity.Server.WebApi
dotnet user-secrets set "ConnectionStrings:IdentityConnection" "Server=YourServer;Database=IdentityViking;Trusted_Connection=False;User ID=YourUser;Password=YourPassword;MultipleActiveResultSets=true;TrustServerCertificate=True"
dotnet user-secrets set "VikingIdentityServerOptions:Secret" "your-identity-server-secret"
```

#### 3. Viking.Identity.Server.WebManagement
- **User Secrets ID**: `aspnet-IdentityServer-5FE82F6F-0884-4871-829E-BCFE700497A2`
- **Required Secrets**:
  - `ConnectionStrings:IdentityConnection` - Database connection string with credentials
  - `OAuth2IntrospectionOptions:ClientSecret` - OAuth2 client secret (if not using environment variable substitution)

```bash
cd Viking.Identity.Server.WebManagement
dotnet user-secrets set "ConnectionStrings:IdentityConnection" "Server=YourServer;Database=IdentityViking;Trusted_Connection=False;User ID=YourUser;Password=YourPassword;MultipleActiveResultSets=true;TrustServerCertificate=True"
```

#### 4. Identity.DataContext (For Design-Time Operations)
- **User Secrets ID**: `aspnet-Identity.DataContext-9A8B7C6D-5E4F-3A2B-1C0D-9E8F7A6B5C4D`
- **Required Secrets**:
  - `ConnectionStrings:IdentityConnection` - Database connection string for Entity Framework Core tools (migrations, etc.)

```bash
cd ../Identity.DataContext
dotnet user-secrets set "ConnectionStrings:IdentityConnection" "Server=YourServer;Database=IdentityViking;Trusted_Connection=False;User ID=YourUser;Password=YourPassword;MultipleActiveResultSets=true;TrustServerCertificate=True"
```

### Generic Connection String Examples

**SQL Server with Integrated Security (Windows Authentication)**:
```
Server=YourServer;Database=IdentityViking;Trusted_Connection=True;Integrated Security=True;MultipleActiveResultSets=true;TrustServerCertificate=True
```

**SQL Server with SQL Authentication**:
```
Server=YourServer;Database=IdentityViking;Trusted_Connection=False;User ID=YourUser;Password=YourPassword;MultipleActiveResultSets=true;TrustServerCertificate=True
```

**SQL Server with Custom Port**:
```
Server=YourServer,1433;Database=IdentityViking;Trusted_Connection=False;User ID=YourUser;Password=YourPassword;MultipleActiveResultSets=true;TrustServerCertificate=True
```

### Managing User Secrets

```bash
# List all secrets for a project
dotnet user-secrets list

# Get a specific secret
dotnet user-secrets get "ConnectionStrings:IdentityConnection"

# Set a secret
dotnet user-secrets set "ConnectionStrings:IdentityConnection" "your-connection-string"

# Remove a secret
dotnet user-secrets remove "ConnectionStrings:IdentityConnection"

# Clear all secrets for a project
dotnet user-secrets clear
```

### Security Best Practices

1. **Never commit credentials** to version control
2. **Use User Secrets for local development** - they are stored outside the repository
3. **Use environment variables or secrets managers** for production deployments
4. **The `.gitignore` file** already excludes `secrets.json` files from version control
5. **User secrets are automatically loaded** by `WebApplication.CreateBuilder()` when `UserSecretsId` is configured in the `.csproj` file

### Git Ignore Coverage

The following patterns are already ignored by `.gitignore`:
- `secrets.json` - Any secrets.json files in the project directories
- User secrets directories are automatically excluded (they're in user-specific system directories outside the repository)

## Annotation servers, image sets, and mirrors

Since 1.1.0 a `Volume` links one **Volume** (VikingXML images, one or more mirrors) to one **AnnotationServer** (one annotation SQL database). Read / Annotate / Review are granted on the annotation server and apply to every volume that shares it; Annotate or Review also imply Read. Volume grants still count (image-only volumes, rollback), and volume-name scopes such as `RC1-Internal.Annotate` keep working.

Mirrors of one image set must be exact clones; clients may load-balance across enabled mirrors (lower priority preferred). A different build of the images is a separate volume pointing at the same annotation server. `Volume.Endpoint` always holds the preferred mirror, so clients that read only `Endpoint` are unaffected.

### Configuration

| Key | Purpose |
|-----|---------|
| `VikingXmlCatalog:AllowedInternalHosts` | Host names or IPs on private networks the catalog sync may fetch VikingXML from (e.g. a VPN-only image host). Set with `VikingXmlCatalog__AllowedInternalHosts__0=10.226.68.238`. Other private and loopback hosts are refused. |
| `VikingXmlCatalog:CatalogMaxResponseBytes` | Size limit for whole-volume VikingXML fetches (default 64 MiB). |
| `VolumeRegistration:AllowedOrganizationalUnitIds` | WebApi: Ids of existing organizational units the capture-watcher client may add volumes to (`VolumeRegistration__AllowedOrganizationalUnitIds__0=12`, `__1=...`). Units that client creates are allowed without being listed: they are members of the group "Units created by volume registration" (listed under Software on the Groups page, site administrators only), which grants no rights. |
| `VikingIdentityServerOptions:CaptureWatcherClientSecret` | Secret of the `capture-watcher` client (client credentials, scopes `identity.volumes.create` and `identity.organizations.create`). Empty: the client is not served. |

### Registration API (capture-watcher)

The WebApi's registration endpoints take a `capture-watcher` access token. Every POST needs `approvedBySlackUserId`, which
is logged with the client id.

| Endpoint | Scope | Answers |
|----------|-------|---------|
| `GET /api/organizationalUnits` | `identity.volumes.create` | Every unit with `allowed`, and the volumes (`volumeId`, `name`, preferred enabled mirror `vikingXmlUrl`) of allowed units. |
| `POST /api/organizationalUnits` `{name, ownerEmail, approvedBySlackUserId}` | `identity.organizations.create` | 201 `{organizationalUnitId, created: true, owner: "granted"}`: a top-level unit; the owner and the site administrators become its Administrators. 200 `created: false` for a unit of exactly that name this client may manage (the owner grant is restored). 409 for any other unit of that name. An owner with no account is emailed a registration link (never returned) and the answer says `owner: "invited"` with `inviteExpiresUtc`; on registering they administer the unit and read its volumes. A repeat while the invitation is open sends no second email; after it expires a new one is sent. 422 `{error: "invalid_owner_email"}` for an email that is not an address; 502 `{error: "invite_email_failed"}` when the email could not be sent (nothing is created). The WebApi reads mail settings from the `Email` section of the management site's `secrets.json`, mounted as `mail.secrets.json`. |
| `POST /api/volumes` `{organizationalUnitId, name, description, vikingXmlUrl, approvedBySlackUserId}` | `identity.volumes.create` | 201 `{volumeId, annotationContextId, created: true}` once the VikingXML was read and the catalog sync ran; the unit's direct Administrators get Access on the context and Read on its annotation server. 200 `created: false` when the URL (endpoint or mirror) is already registered in that unit. 409 when it is registered in another unit or the name is taken. 403 for a unit that is not allowed. 422 when the VikingXML cannot be read; nothing is created. |
| `GET /api/volumes?vikingXmlUrl=` | `identity.volumes.create` | The same body as the POST for a URL registered in an allowed unit, else 404. |

### Upgrade order

1. Deploy IdentityServerStandalone (applies the `AddAnnotationServersAndVolumes` migration), WebApi, and WebManagement on 1.1.0. Check `GET /version` or the `X-Service-Version` header on each. Older builds cannot read annotation server rows, so finish this step before step 2.
2. WebManagement → Administration → **Volume Catalog Sync** → *Sync all volumes*. Review volumes that did not link (fetch failures, image-only volumes).
3. Same page → *Copy volume grants to annotation servers*. Review the widened-access report: anyone granted one volume now reaches the other volumes that share its annotation database.
4. A later release removes the copied Volume grant rows (image-only volumes keep theirs).

### Additional Resources

- See project-specific README files for detailed configuration:
  - `Identity.DataContext/README.md` - Database and migrations configuration
  - `Viking.Identity.Server.WebApi/README.md` - WebApi configuration and Docker setup
