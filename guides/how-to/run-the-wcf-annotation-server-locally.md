# Run the WCF annotation server against a local SQL Server

Host a Debug build of the WCF annotation server in IIS Express on your own machine, on the local test database, so
you can attach a debugger and see that a server change starts before you deploy it.

The WCF annotation server is the one the released Viking client writes every structure, location and link through.
Its source is in Viking `Net4.8`, `Servers/AnnotationService`.

> [!IMPORTANT]
> How far this goes (checked 2026-12-06): the server starts, loads its configuration and answers its service page
> (step 6). Making Viking call it is **not set up** (see [Calling it from Viking](#calling-it-from-viking)). To test a
> change end to end, still deploy it to the Debug folder as on
> [Debug the IIS services](https://github.com/jamesra/Viking/blob/dev/guides/how-to/debug-the-iis-services.md), "What to do instead".

## Why the committed web.config doesn't run as is

The live servers keep their own `web.config`; deploys copy only the binaries. The `web.config` in the
repository is not that file, and on a development machine it fails in two places:

- The service certificate is looked up by the subject `codepharm.net` in the local machine store, which a
  development machine does not have.
- The connection string `ConnectomeEntities` names a lab SQL Server with Windows sign-in.

Step 4 makes a local copy with those two things changed. Never commit that copy: it holds the local `sa` password.

## Before you start

- The Viking `Net4.8` checkout (`Viking-Net4.8`) and a .NET SDK. The project is an SDK-style `net48` library, so it
  also needs the .NET Framework 4.8 developer pack (installed with Visual Studio).
- IIS Express (installed with Visual Studio's ASP.NET workload) in `C:\Program Files\IIS Express`. Its installer binds
  its own `localhost` certificate to ports 44300 to 44399; this page uses 44300.
- The Viking `dev` checkout, for the local SQL Server.

## 1. Start the local SQL Server

% check: skip needs Docker Desktop

```powershell
Viking/Servers/GrpcAnnotationService/scripts/Start-AnnotationTestStack.ps1
```

It runs the container `viking-annotation-sql` on `localhost,1433` with the database `AnnotationTest`, which has the
same schema (`DBVersion` steps) as a volume's annotation database
([Run the servers locally, step 1](https://github.com/jamesra/Viking/blob/dev/guides/how-to/run-the-servers-locally.md)). Its `sa` password is in
`Builds\AnnotationSql\.env` under the script's `-DockerRoot` (default `D:\Docker`, or `NORNIR_DOCKER_USER_ROOT` when
set; `stack.ps1` calls the same folder `-Root`); change the path in step 4 if yours differs.

## 2. Build the Debug configuration

% check: skip needs a Windows shell with the .NET SDK

```powershell
dotnet build Viking-Net4.8/Servers/AnnotationService/AnnotationService/AnnotationService.csproj -c Debug
```

The output is `Servers/AnnotationService/AnnotationService/bin/Debug/net48/`. If `dotnet build` fails, build the
project in Visual Studio instead.

## 3. Lay out a site folder

IIS wants `web.config` at the top, the assemblies in `bin`, and the service loads its native spatial libraries from
`SqlServerTypes` at the top too (`AnnotateService.cs` passes the site root to the loader). Make the folder outside the
checkout:

% check: skip needs a Windows shell

```powershell
$out  = Resolve-Path Viking-Net4.8/Servers/AnnotationService/AnnotationService/bin/Debug/net48
$site = "$env:USERPROFILE\wcf-local\site"
New-Item -ItemType Directory -Force "$site\bin" | Out-Null
Copy-Item "$out\*" "$site\bin" -Recurse -Force
Copy-Item "$out\SqlServerTypes" $site -Recurse -Force
Remove-Item "$site\bin\web.config"
```

## 4. Write the local web.config

In the same PowerShell 7 window:

% check: skip needs a Windows shell

```powershell
$pw = (Select-String '^MSSQL_SA_PASSWORD=(.+)$' D:\Docker\Builds\AnnotationSql\.env).Matches[0].Groups[1].Value
[xml]$w = Get-Content "$out\web.config" -Raw
foreach ($n in $w.SelectNodes('//serviceCertificate')) { $n.SetAttribute('findValue', 'localhost') }
($w.configuration.connectionStrings.add | Where-Object name -eq 'ConnectomeEntities').connectionString =
    "metadata=res://*/;provider=System.Data.SqlClient;provider connection string=`"data source=localhost,1433;initial catalog=AnnotationTest;user id=sa;password=$pw;multipleactiveresultsets=True;Command Timeout=300`""
$w.Save("$site\web.config")
```

The `localhost` certificate the service now asks for is the one IIS Express installed in the local machine store.

## 5. Give IIS Express a site with HTTPS

The server's binding is HTTPS only, so it needs an HTTPS site; `iisexpress /path:` serves HTTP only. Copy IIS
Express's template configuration and add one site:

% check: skip needs a Windows shell with IIS Express

```powershell
$root = "$env:USERPROFILE\wcf-local"
[xml]$a = Get-Content 'C:\Program Files\IIS Express\config\templates\PersonalWebServer\applicationhost.config' -Raw
$s = $a.CreateElement('site'); $s.SetAttribute('name', 'WcfLocal'); $s.SetAttribute('id', '7')
$app = $a.CreateElement('application'); $app.SetAttribute('path', '/'); $app.SetAttribute('applicationPool', 'Clr4IntegratedAppPool')
$vd = $a.CreateElement('virtualDirectory'); $vd.SetAttribute('path', '/'); $vd.SetAttribute('physicalPath', $site)
$b = $a.CreateElement('bindings'); $bb = $a.CreateElement('binding')
$bb.SetAttribute('protocol', 'https'); $bb.SetAttribute('bindingInformation', '*:44300:localhost')
$app.AppendChild($vd) | Out-Null; $s.AppendChild($app) | Out-Null; $b.AppendChild($bb) | Out-Null; $s.AppendChild($b) | Out-Null
$a.configuration.'system.applicationHost'.sites.PrependChild($s) | Out-Null
$a.Save("$root\applicationhost.config")
```

## 6. Start it and check it answers

% check: skip needs a Windows shell with IIS Express

```powershell
& 'C:\Program Files\IIS Express\iisexpress.exe' /config:$root\applicationhost.config /site:WcfLocal /systray:false
```

It logs each request in that window; leave it running. In a second window:

% check: skip needs the local WCF server running

```powershell
(Invoke-WebRequest https://localhost:44300/Annotate.svc -UseBasicParsing -SkipCertificateCheck).StatusCode
```

Expect `200`; in a browser the page reads "You have created a service." The service is also served as
`service.svc` (both names are in `serviceActivations`). The first request after a start takes several seconds.

## 7. Debug and rebuild

- **Debug:** in Visual Studio, **Debug > Attach to Process**, pick `iisexpress.exe`, code type **Managed (.NET
  Framework 4.x)**. Breakpoints in `AnnotateService.cs` are hit when a request arrives.
- **After a code change:** press Q in the IIS Express window to stop it, build (step 2), copy the binaries again (the
  `Copy-Item "$out\*"` line of step 3), and start it (step 6). The local `web.config` stays.
- **To remove it:** stop IIS Express and delete `%USERPROFILE%\wcf-local`. It holds the `sa` password.

(calling-it-from-viking)=

## Calling it from Viking

Not set up today; nobody has done it. What stands in the way, from the code:

- **Address.** Viking takes the annotation address from Identity first. The `Endpoint` in the volume's
  `VolumeToEndpoint` element is used only when Identity names none (`IdentityEndpoints.ResolveAnnotationServiceEndpoint`).
  So Viking needs a volume whose Identity record or VikingXML names `https://localhost:44300/Annotate.svc`.
- **Sign-in.** The server accepts access tokens issued by `https://identity.codepharm.net:5001/` for the audience
  `Viking.Annotation.API`, and reads the caller's roles from scopes named `<VolumeName>.<Role>`. `VolumeName` comes
  from the `VolumeName` app setting (`RC1Test` in the repository's `web.config`), so the token must carry roles for
  the volume that setting names.

Until both are solved, test calls on the Debug folder after a deploy, as on
[Debug the IIS services](https://github.com/jamesra/Viking/blob/dev/guides/how-to/debug-the-iis-services.md).

## Troubleshooting

| Message | Cause | Fix |
|---|---|---|
| `Native assembly not found: ...\SqlServerTypes\x64\msvcr120.dll` | `SqlServerTypes` is only under `bin`. | The second `Copy-Item` of step 3, then restart IIS Express. |
| `Cannot find the X.509 certificate using the following search criteria` | No certificate with that subject in the local machine store. | Step 4 sets `localhost`; check `Get-ChildItem Cert:\LocalMachine\My` lists `CN=localhost`. |
| Nothing listens on 44300 | IIS Express did not start, or another site holds the port. | Read the IIS Express window; pick another port from 44301 to 44399 in step 5. |
