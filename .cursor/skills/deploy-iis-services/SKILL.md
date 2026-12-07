---
name: deploy-iis-services
description: >-
  Builds and deploys the IIS-hosted Viking services (ConnectomeODataV4 OData, DataExport, the WCF
  AnnotationService, and any IIS service added later) to the Debug and Release folders on
  \\OPR-MARC-WEBSV2\Services, which every volume (RC1, ...) runs from. Use when deploying or updating
  OData, Export or Annotation, when a server fix must reach RC1, when an IIS endpoint such as
  /RC1/OData/Scale() answers 500 after a fix was made, or when adding a new IIS service to the deploy.
---

# Deploy IIS-hosted services

The legacy services run on Windows IIS on **OPR-MARC-WEBSV2**. Every volume's IIS applications
(`/RC1/OData`, `/RC1/Annotation`, `/RC1/Export`, ...) point at one shared copy of the binaries, so a deploy
updates **every volume at once**. Docker services are not deployed this way (see `docker-config-and-builds-location`).

## 0. Commit and merge first

A fix that is only in a working tree, or only on a side branch, is not deployed and will regress: RC1 served
`Scale()` HTTP 500 for a day because its fix sat uncommitted. Before deploying:

- Commit the change on `dev` in `D:\src\git\Viking` (Annotation: on `Net4.8` in `D:\src\git\Viking-Net4.8`). If the work was done on a worktree branch, merge `dev`
  into it, then fast-forward `dev` (`git merge --ff-only <branch>` in the main checkout). No feature branches.
- Build from the main checkout as it stands. Uncommitted edits from other sessions are included; that is expected.
- Commit locally only; push only when the user asks.

## 1. Where things are

Share `\\OPR-MARC-WEBSV2\Services` (= `C:\Services` on the host; `\\OpR-Marc-WebSv2\C$\Services` also works).
`OpR-Marc-WebSvc` does **not** resolve from the build machine; use `OPR-MARC-WEBSV2`.
Use PowerShell for the UNC paths (Git Bash `ls //host/share` fails).

```
Services\
  Release\  OData\  AnnotationService\  Export\      <- what the volume apps run (RC1 uses Release)
  Debug\    OData\  AnnotationService\  Export\      <- some test apps (see below)
  Sites\RC1\                                         <- empty; the live per-volume folders are C:\inetpub\wwwroot\<volume>
  _<service>-<config>-backup-<yyyyMMdd-HHmmss>\      <- backups taken before each deploy
```

Always deploy **both** Debug and Release builds, each to its own folder.

Who runs Debug (applicationHost.config, 2026-12-07): OData `/RC1Test/OData`; Export `/RC1Test/Export` and
`/RC1Empty/Export`; Annotation `/Neitz`, `/NeitzTemporalMonkeyDebug`, `/NeitzTemporalMonkeyTokenTest` and the
`/Neitz*/Annotation2` apps. Everything else, including all of `/RC2Test`, runs Release. To re-check, read
`\\OPR-MARC-WEBSV2\C$\Windows\System32\inetsrv\config\applicationHost.config` (readable over the share).

**Disk space.** The host's C: was down to 80 MB free on 2026-12-07 and robocopy failed with ERROR 112. Check
`cmd /c dir \\OPR-MARC-WEBSV2\C$\` before backing up: one round of backups takes about 3 GB (Export Release alone
1.2 GB). If space is short, move this deploy's Export backups to `D:\Backups\OPR-MARC-WEBSV2` and say so.

| Service | Project | Build | Output to copy | Target | Keep on target (never overwrite) | Check |
|---|---|---|---|---|---|---|
| OData | `Servers/ConnectomeODataV4/ConnectomeODataV4.csproj` (SDK, net48) | `dotnet build -c <Config>` | `Servers/ConnectomeODataV4/bin/<Config>/net48/` | `<Config>\OData\bin` | `..\Web.config`, `..\Global.asax`, `bin\SqlServerTypes\` (only on the server) | `GET /RC1/OData/Scale()` → 200 with X/Y/Z |
| Annotation (WCF) | `Servers/AnnotationService/AnnotationService/AnnotationService.csproj` in **Viking-Net4.8** (`D:\src\git\Viking-Net4.8`, branch `Net4.8`; SDK, net48) | `dotnet build -c <Config>` | `bin/<Config>/net48` (holds `AnnotationService.dll`; `DeployProduction.cmd` defaults to `bin\Release\net48` since Net4.8 407195df) | `<Config>\AnnotationService\bin` | `web.config`, `webText.config`, `..\SqlServerTypes\`, `..\GraphClasses\`, `..\Service\`, `..\*.svc` | `GET /RC1/Annotation/Service.svc` → 200 |
| Export | `Servers/DataExport/DataExport.csproj` (net9.0) | `dotnet publish -c <Config> -o <scratch>\export-<Config>` | the publish folder | `<Config>\Export` | `web.config`, `appsettings*.json`, `logs\`, `Output\`, `Resources\` | `GET /RC1/Export/` → 200 |

`deploy/Deploy-VikingIis.ps1` wraps older scripts (`-Action Annotation` copies Release only; `Export` and
`Certificate` must run on the IIS host as Administrator). It has no OData action and no Debug deploy, so use the
steps below for binaries and keep that script for certificates.

A new IIS-hosted service gets a row here: its project, build command, output folder, target folder, the
server-owned files to keep, and an URL that proves it runs.

## 2. Build

From `D:\src\git\Viking` (Annotation from `D:\src\git\Viking-Net4.8`; VS MSBuild if `dotnet build` fails), for each config:

```bash
dotnet build Servers/ConnectomeODataV4/ConnectomeODataV4.csproj -c Release -nologo -v q
dotnet build Servers/ConnectomeODataV4/ConnectomeODataV4.csproj -c Debug -nologo -v q
```

In Git Bash write MSBuild switches as `-p:Name=Value`; `/p:` is rewritten as a path and the build fails
("Only one project can be specified"). Confirm the fix is in the output when it matters (for example list the
assembly's types with `System.Reflection.Metadata`) rather than trusting a timestamp.

## 3. Compare before copying

0. **Database version.** The volume databases lag the dev script (RC1 at DBVersion 83, RC2 at 85 on 2026-12-07;
   dev goes past 110). Grep the service and `ConnectomeDataModel` for procedures, functions, tables and columns
   added after the oldest volume's version in `Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql`, and
   compare with the build that is deployed now (its commit is in the DLL's ProductVersion). Don't deploy a build that
   needs objects those databases lack.

For each config, in PowerShell:

1. **Binding redirects** (net48 services): the server's `Web.config` is kept, so its `<runtime>` redirects must
   still match the build. Compare `dependentAssembly` name + `bindingRedirect newVersion` between the repo's
   `Web.config` and the deployed one. If they differ, update the deployed `Web.config`'s `<runtime>` section only
   (its connection strings and app settings are server-specific) and say so.
2. **File lists**: `Compare-Object` the build output and the target. Files only on the target (such as
   `SqlServerTypes\`) stay; files only in the build are new.

## 4. Back up, then copy

```powershell
$ts = Get-Date -Format 'yyyyMMdd-HHmmss'; $root = '\\OPR-MARC-WEBSV2\Services'
foreach ($c in 'Release','Debug') {
  robocopy "$root\$c\OData" "$root\_odata-$($c.ToLower())-backup-$ts" /E /R:1 /W:1 /NFL /NDL /NJH /NP
  if ($LASTEXITCODE -ge 8) { throw "backup $c failed" }
  robocopy "D:\src\git\Viking\Servers\ConnectomeODataV4\bin\$c\net48" "$root\$c\OData\bin" /E /R:2 /W:2 /NFL /NDL /NJH /NP
  if ($LASTEXITCODE -ge 8) { throw "deploy $c failed" }
}
$global:LASTEXITCODE = 0
```

- Never `/MIR` or `/PURGE`: that deletes server-only files. Exclude the "keep" files with `/XF` / `/XD` when
  the source contains them (Export's publish output has its own `web.config` and `appsettings.json`).
- robocopy exit codes 0-7 are success (1 copied, 2 extra files on target, 3 both); 8 or more is failure.
- Copying into `bin` recycles the application; the first requests after a deploy can fail while it starts.
- Annotation: the build output holds its own `web.config`; copy with `/XF web.config webText.config`.
- Export runs in-process (ANCM), so `DataExport.dll` is locked while any Export app runs. Write `app_offline.htm`
  into every app folder whose `web.config` names that config's DLL (`C:\inetpub\wwwroot\<volume>\Export`, found by
  `Select-String -SimpleMatch 'C:\Services\<Config>\Export\DataExport.dll'`), wait until the DLL opens for write,
  copy with `/XF web.config appsettings*.json /XD logs Output Resources`, then delete every `app_offline.htm` in a
  `finally`. No admin rights needed.
- The server `appsettings.json` has no `Corrections` section, so Morphology exports are uncorrected (a blank
  `Corrections:StosGroup` applies no correction, by design).

## 4a. No error detail to clients (James, 2026-12-07, #220)

The server configs were changed so clients get short error messages and errors are logged on the server. Keep
them that way; a config copied from the repo or an old backup must not bring these back:

- Every volume root `C:\inetpub\wwwroot\<volume>\web.config` and both OData `Web.config`s: `customErrors
  mode="RemoteOnly"` (never `Off`). The OData apps inherit from the volume root as well.
- Annotation `web.config` (Release and Debug): `includeExceptionDetailInFaults="false"`, `messageLogging` all
  `false`, no `System.ServiceModel.MessageLogging` listener, and a `System.ServiceModel` source at `Warning` writing
  `C:\Logs\WCFAnnotation-<Config>-errors.svclog` (errors only, no message bodies).
- No Failed Request Tracing rules (`<traceFailedRequests>` `<add path="*">`) in any of these files.
- Export: `ASPNETCORE_ENVIRONMENT=Production` in every Export `web.config`.

Check after a deploy: a bad `$filter` on `/RC1/OData/Structures` answers 400 with only a message, and
`/RC1/OData/ResidualFieldLocations(MinLocations=3)` (RC1 lacks that DBVersion 84 procedure) answers 500
"An error has occurred." with no `innererror`.

## 5. Verify

- `curl` each service's check URL from the table (expect 200 and a sane body).
- Then run a real client against it (for OData, the MonogameTestbed launch config the user uses, or a small
  probe over `AnnotationVizLibODataClient`), because a hand-typed curl can pass where the client's query fails.
  Print the inner `DataServiceClientException` message: the outer one only says "An error occurred while
  processing this request".
- Report the commit deployed, both target folders, the backup folder names, and the verification results.

To roll back, robocopy the `_..._backup-<ts>` folder back over the target.
