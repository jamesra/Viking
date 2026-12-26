---
name: deploy-identity-server
description: Rebuild and restart the Identity server container (IdentityServer, WebApi, management site at identity.codepharm.net:4001) on this workstation from the live Viking checkout, and check it came back. Use when an Identity or management-site change must go live.
---

# Deploy the Identity server

This is the working Identity (identity.codepharm.net), deployed from `D:\Docker\Builds\IdentityServer`. The web host's
`stack.ps1 viking-identity` (identity.connectomes.pitt.edu) is a placeholder for network tests only;
changes there go through HypV1's session, not this skill.

Deploy at any time without asking; the restart takes seconds (James, 2026-12-26). The build uses the live `D:\src\git\Viking\Servers` tree, so other
sessions' uncommitted edits there go live too: check `git status -- Servers` first.

Which programs read each volume through Identity (contexts, endpoints, service assignments), and what to check before
changing a context: the `volume-consumers` rule (`.cursor/rules/volume-consumers.mdc`).

## Steps

`D:\Docker\Builds\IdentityServer\restart_omni.cmd` runs `up --build` attached (it blocks the shell), so run its
compose steps yourself, detached, from PowerShell:

```powershell
$d = 'D:\Docker\Builds\IdentityServer'
$env:DUENDE_KEY_PATH = 'D:\Docker\mounted-configs\IdentityServer\Duende_License.key'
$env:IDENTITY_BUILD_CONTEXT = 'D:/src/git/Viking/Servers'
Set-Location D:\src\git\Viking\Servers
# The image's org.opencontainers.image.revision label: the Viking commit, "-dirty" when Servers has local edits.
$env:SOURCE_REVISION = (git rev-parse --short HEAD) + $(if (git status --porcelain -- .) { '-dirty' } else { '' })
$a = '-f', "$d\docker-compose.legacy.yml", '--env-file', "$d\.env.All", '--env-file', "$d\.env.All.Production", '--env-file', "$d\.env.All.Docker"
$log = "$d\_deploy-$(Get-Date -Format yyyyMMdd)-<topic>.log"
docker-compose @a build --pull *> $log    # --pull: a fresh .NET base image (security fixes); stop here if it fails
docker-compose @a up -d *>> $log   # recreates identityserver-identity-all-services-1 only
```

Every `${VIKING_*}` name in `IdentityServerStandalone/appsettings*.json` must be defined (an empty value is fine) in
`.env.All.Docker`, or the server throws at startup on the unresolved name. Before rebuilding after a new client
secret was added (e.g. `VIKING_REVIEW_CLIENT_SECRET`, `VIKING_REVIEW_AGENT_WORKSTATION_CLIENT_SECRET`,
`VIKING_REVIEW_AGENT_BUILD2_CLIENT_SECRET`), check the file has the line.

A new EF migration in `Identity.DataContext` applies at startup. Test it first, never against the live DB:
`pwsh Servers/Identity.DataContext/Test-Migration.ps1` runs the newest one up, down and up again in a throwaway SQL
Server container on a free loopback port, checks the model snapshot, and removes the container. A migration that moves
data needs seeded rows; do that by hand in a throwaway container. Seed in separate `sqlcmd` batches: `-b` aborts the
whole batch on the first error, so a failed insert hides the rest. AspNetUsers rows need `RegistrationDate`,
`GivenName` and `FamilyName`.

## Check

- For the first ~30 s HTTPS fails ("SSL connection could not be established") and health shows `starting`; that is
  normal. Check again (don't sleep-loop in the shell; use Monitor or a second call).
- `https://identity.codepharm.net:5001/.well-known/openid-configuration` (Identity; port 443 on this host is not
  Identity and fails TLS) and `https://identity.codepharm.net:4001/` (management) answer 200, and
  `docker logs --tail 15 identityserver-identity-all-services-1` shows `[MGMT]` requests and no exceptions.
- It won't start: Identity needs SQL at startup. First check that no Docker network took a LAN subnet
  (`docker network inspect` for 192.168.x; deploy-hosts rule).
- TLS comes from the host's `viking-certs` renewer (`docker-letsencrypt-sidecar` skill; the certificate name and folder
  are in the environment map). Identity's management process reads its certificate path from the mounted
  `secrets.json` (`SSL` section), not from the compose environment, so a certificate path change goes in both. After a
  change, check that 5001, 6001 and 4001 all serve the new certificate.
