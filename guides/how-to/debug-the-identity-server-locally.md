# Debug the Identity server and management site locally

Run the three Identity apps (the sign-in server, the permissions WebApi and the management site) from source on your
own machine, against your own throwaway databases, and step through them in a debugger.

Identity decides who may open, annotate and review each volume. A local copy lets you change that code without
touching anyone's accounts or grants.

## Which Identity to use

| Identity | What it is | Use it for |
|---|---|---|
| **DevTest Identity** (`Servers/IdentityServer/DevTest`) | A small sign-in server with one test user and the test clients, all in memory. It has no management site and no WebApi. | Tests of the annotation server and client code: [run the servers locally](run-the-servers-locally.md). |
| **Local Identity from source** (this page) | The real three apps with their own SQL databases on your machine. | Changing Identity, the management site or permissions. |
| **Live Identity**, `identity.codepharm.net` | The working Identity, deployed from the [dev box](https://connectomes.pitt.edu/reference/host-layout.html#dev-box) with the `deploy-identity-server` skill in the Viking repository (`.cursor/skills/deploy-identity-server/SKILL.md`). | Never for debugging. Deploy to it only after the change works here. |

The three apps are in Viking `dev`, `Servers/IdentityServer`:

| App | Project | Local address |
|---|---|---|
| Sign-in server (Duende IdentityServer, the token issuer) | `IdentityServerStandalone` | `https://localhost:5001` |
| Permissions WebApi | `Viking.Identity.Server.WebApi` | `https://localhost:6001` |
| Management site (login page, users, groups, volumes) | `Viking.Identity.Server.WebManagement` | `https://localhost:4001` |

The sign-in server sends people to the management site to log in. The two share a login cookie, so to test sign-in
from a client you run both.

## Before you start

- The Viking `dev` checkout and the .NET 10 SDK ([build and test from source](build-and-test-from-source.md)).
- Docker Desktop, for a throwaway SQL Server.
- Ports 4001, 5001 and 6001 free. The apps load the committed `Servers/IdentityServer/.env.Development` and your
  `.env` at start. The ports are `IDENTITY_STANDALONE_CONTAINER_HTTPS_PORT`, `IDENTITY_WEBAPI_CONTAINER_HTTPS_PORT`
  and `IDENTITY_MANAGEMENT_CONTAINER_HTTPS_PORT` (5001, 6001 and 4001 in `.env.Development`). A variable already set
  in your shell is never replaced by a `.env` file, so you can move a port by setting it in the shell. A machine that
  runs the Identity container itself already uses these ports.

## 1. Start a throwaway SQL Server

Use the test stack's SQL Server container (`viking-annotation-sql` on `localhost,1433`):

```powershell
Viking/Servers/GrpcAnnotationService/scripts/Start-AnnotationTestStack.ps1
```

Its `sa` password is in `D:\Docker\Builds\AnnotationSql\.env` ([run the servers locally](run-the-servers-locally.md),
step 1). On first start the sign-in server creates two databases there by migration: `IdentityViking` (accounts,
groups, volumes, grants) and `IdentityPersistedGrants` (tokens and signing keys). The names are fixed in
`appsettings.json`.

## 2. Make a certificate for localhost

All three apps serve HTTPS with the certificate in their `SSL` settings. Without one, each falls back to the .NET
development certificate, and fails at start if the machine has none; none of them answers plain HTTP. Create and trust the .NET development
certificate:

% check: skip needs a Windows shell with the .NET SDK

```powershell
dotnet dev-certs https --trust
```

Trusting it lets your browser and the apps' own calls to each other (token checks, discovery) accept it. To use
your own certificate instead, set `SSL__CertificatePath` and `SSL__KeyPath` in step 3.

## 3. Write the local settings file

Create `Viking/Servers/IdentityServer/.env`. Git ignores it; the apps find it by searching up from their folder.
Every `${NAME}` in the `appsettings*.json` files must have a value (empty is allowed), or the app stops at start.

```text
SQL_SERVER_HOST=localhost
SQL_SERVER_PORT=1433
SQL_SERVER_USER=sa
SQL_SERVER_PASSWORD=<the sa password from step 1>

IDENTITY_STANDALONE_HTTPS_PORT=5001
IDENTITY_WEBAPI_HTTPS_PORT=6001
IDENTITY_MANAGEMENT_HTTPS_PORT=4001

# Client secrets: any local random strings. Empty VIKING_* secrets leave those clients unregistered.
IDENTITY_SERVER_SECRET=<random>
IDENTITY_SERVER_API_SECRET=<random>
IDENTITY_SERVER_MVC_SECRET=<random>
IDENTITY_SERVER_RO_VIKING_SECRET=<random>
VIKING_SBFSEM_TOOLS_CLIENT_SECRET=
VIKING_CORRECTIONS_CLIENT_SECRET=
VIKING_SEGMENTATION_CLIENT_SECRET=
VIKING_GALLERY_TEM_CLIENT_SECRET=
VIKING_GALLERY_SEM_CLIENT_SECRET=
VIKING_REVIEW_CLIENT_SECRET=
VIKING_REVIEW_AGENT_WORKSTATION_CLIENT_SECRET=
VIKING_REVIEW_AGENT_BUILD2_CLIENT_SECRET=

# The appsettings files name identity.codepharm.net; point every URL at this machine instead.
VikingIdentityServerOptions__Authority=https://localhost:5001/
VikingIdentityServerOptions__ManagementPublicUrl=https://localhost:4001/
JwtBearerOptions__Authority=https://localhost:5001/
OAuth2IntrospectionOptions__Authority=https://localhost:5001/
WebApiOptions__BaseUrl=https://localhost:6001/
```

If you moved a port (Before you start), use the same port in these URLs and in the checks in step 5.

Leave `HOSTING_ENVIRONMENT` unset (it then means `Local`) and run as `Development`. Only that pair lets the apps
start without the production signing certificate and keep their data-protection keys unencrypted on disk.

The apps layer the files `.env`, then `.env.<ASPNETCORE_ENVIRONMENT>`, then `.env.<HOSTING_ENVIRONMENT>`; a later
file overrides an earlier one, and a variable set in your shell beats all of them. Environment variables also beat
.NET user secrets.

## 4. The shared key ring

The management site writes the login cookie and the sign-in server must read it, so the two need the same
data-protection keys. Outside Docker both keep them in
`%LOCALAPPDATA%\Viking\IdentityServer\DataProtectionKeys`, so there is nothing to set up. The WebApi reads no login
cookie and uses the ASP.NET default key store.

## 5. Start the three apps

Open three PowerShell windows. In each, go to the project folder and start it:

% check: skip needs a Windows shell with the .NET SDK

```powershell
Set-Location Viking/Servers/IdentityServer/IdentityServerStandalone
dotnet run
```

Then the same in `Viking.Identity.Server.WebApi` and in `Viking.Identity.Server.WebManagement`. Start the sign-in
server first: it applies the database migrations. `Servers/IdentityServer/run_servers.cmd` opens all three windows
the same way. `dotnet run` uses each project's launch profile (`Properties/launchSettings.json`), which sets
`ASPNETCORE_ENVIRONMENT=Development`. The port each app listens on comes from its `*_CONTAINER_HTTPS_PORT` variable,
not from the profile's `applicationUrl`. Expect `Hosting environment: Development`, `Starting IdentityServer` and no
`Fatal` line in the sign-in server's window, and `Now listening on: https://[::]:<port>` in each.

Check each one answers:

% check: skip needs the local Identity apps running

```powershell
curl.exe https://localhost:5001/.well-known/openid-configuration
curl.exe -o NUL -w "%{http_code}\n" https://localhost:4001/Account/Login
```

The first prints a discovery document whose `issuer` is `https://localhost:5001/`. If it names
`identity.codepharm.net`, the URL overrides in step 3 did not load.

Without a Duende licence file the sign-in server runs unlicensed and says so in the log. That is fine on your
machine.

## 6. Make yourself the administrator

Open `https://localhost:4001/Account/Register` and register. The first account in an empty database gets the
**Administrator** role, and in `Development` its e-mail counts as confirmed, so you are signed in at once. Create organizations,
volumes and grants from the menus as on [manage users and permissions](https://connectomes.pitt.edu/how-to/manage-users-and-permissions.html).

## 7. Debug

In Visual Studio or Rider, **Attach to Process** and pick the `Viking.Identity.Server.Standalone`,
`Viking.Identity.Server.WebApi` or `Viking.Identity.Server.WebManagement` process. You can also start from the
committed launch profiles.

Every app logs to the console. The sign-in server also writes a daily JSON file `IdentityServerApiLogs*.json` in its
project folder, and the management site writes `IdentityManagerLogs*.json` and `IdentityServerManagement*.json` in
its own. The WebApi logs to the console only.

To stop, press Ctrl+C in each window. To start from empty databases, drop `IdentityViking` and
`IdentityPersistedGrants` in the SQL container and delete the `*.xml` files in `%LOCALAPPDATA%\Viking\IdentityServer\DataProtectionKeys`.

## Troubleshooting

| Message | Cause | Fix |
|---|---|---|
| `No value found for configuration variable ...` | A `${NAME}` in an `appsettings*.json` file has no value. | Add `NAME=` to `.env` (step 3). |
| `IdentityServer signing certificate is missing or unusable. Refusing to start with developer signing credentials outside local Development.` | `ASPNETCORE_ENVIRONMENT` is not `Development`, or `HOSTING_ENVIRONMENT` is `Docker`. | Set `Development` and leave `HOSTING_ENVIRONMENT` unset. |
| `Data Protection requires the SSL certificate to encrypt keys at rest outside local Development.` | Same cause, in the management site. | Same fix. |
| `schannel: SEC_E_UNTRUSTED_ROOT` from `curl.exe` in step 5 | The .NET development certificate exists but is not trusted. | Step 2 (`dotnet dev-certs https --check --trust` tells you whether it is trusted). |
| `SSL certificate not found; using the ASP.NET development certificate`, then the app stops at start | No `SSL` settings and no development certificate on the machine. | Step 2. |
| `Failed to bind to address https://[::]:5001: address already in use.` | Another Identity (often the container) holds the port. | Set `IDENTITY_STANDALONE_CONTAINER_HTTPS_PORT`, `IDENTITY_WEBAPI_CONTAINER_HTTPS_PORT` and `IDENTITY_MANAGEMENT_CONTAINER_HTTPS_PORT` to free ports in your shell, and the URLs in step 3 to match. |
| `A network-related or instance-specific error occurred while establishing a connection to SQL Server.` | The SQL container is not running, or `SQL_SERVER_HOST`/`SQL_SERVER_PORT` are wrong. | `docker ps`, then step 1. |
| Logging in at the management site works, but a client's sign-in returns to the login page | The two apps do not share a key ring. | Both must use `%LOCALAPPDATA%\Viking\IdentityServer\DataProtectionKeys` (step 4); restart both. |
