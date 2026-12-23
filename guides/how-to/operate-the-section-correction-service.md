# Operate the section-correction service

Check when each volume's correction maps were last built, rebuild one volume now, and read why a rebuild failed.

The service (`viking-corrections`, on the web host) builds one residual correction map per volume and
StosGroup: how far points still sit from the consensus of the neighbouring sections after registration.
Viking uses the maps to straighten cells across sections, so a stale or failed map shows annotators a cell that
jogs where the registration is off. The maps are computed from the annotations; they never change them.
Settings and the rebuild schedule: [Section correction](https://connectomes.pitt.edu/reference/viking/server/deployment/corrections.html).
Protocol: [AnnotateSectionCorrections](https://connectomes.pitt.edu/reference/viking/server/developerdocs/grpc/annotate-section-corrections.html).

## When maps are rebuilt

Without you doing anything:

- at start (`Rebuild__RunOnStartup`, default on), every assigned volume is checked;
- every `Rebuild__CheckInterval` (default 24 h), a volume whose annotations or `.stos` files changed is rebuilt,
  once its newest edit is `Rebuild__QuietMinutes` old (default 60), so a tracing session is not caught halfway;
- at `Rebuild__Cron` (default Sunday 02:00 UTC), everything is rebuilt.

Rebuild by hand after a registration was corrected, a volume was added, or a rebuild failed.

## 1. Open the console menu

The menu runs inside the container and talks to the service over the container's loopback port; nothing outside
the container can start a rebuild.

```powershell
stack.ps1 viking-corrections exec -Service section-correction-service -Target web -- correction-menu
```

On the web host itself, drop `-Target web` (`stack` is the alias for `stack.ps1` there).
It prints the service version, then the menu:

```text
Section correction service 1.9.0

  1) Status
  2) Refresh volume
  3) Exit
Choose:
```

## 2. Read the status

Choose `1`:

```text
Rebuild: idle
  last started   2026-12-06 13:17
  last completed 2026-12-06 13:19

  Volume          StosGroup             Built (UTC)       Age
  RC1             grid16                2026-11-15 22:12  21d 0h ago
  RC1             SliceToVolume1        2026-12-06 02:34  19h 39m ago
```

- `Rebuild: RUNNING` shows the volume and step being built, and `<done>/<total> sets`.
- `last error` appears only when the last pass failed; it names each failed volume and StosGroup.
- `no corrections yet` in the Built column: the volume is assigned but has no published map.
- An Age much older than the check interval means rebuilds of that volume are failing or being skipped: read the
  log (step 4).

The status lives in memory: after a restart it is empty until the first pass.

To read the status from a script, without a terminal, feed the choices on standard input (on the web host):

```bash
printf '1\n3\n' | docker exec -i <c> correction-menu
```

`<c>` is the container name from `stack viking-corrections ps`.

## 3. Rebuild one volume

1. Choose `2`. The menu lists every volume Identity assigned to this service, then `A) All volumes` and `B) Back`.
2. Enter the volume's number, or `A`.
3. Answer `Rebuild <volume> even if its corrections are current? [y/N]`. `N` rebuilds only what changed; `y`
   rebuilds anyway (after a registration fix the service cannot detect, or a new builder version).
4. Watch the progress bar until `Rebuild finished.` Any key stops watching; the rebuild carries on in the service.
   Choose `1` later to check on it.

Only one rebuild runs at a time. While one runs, a second request answers `A rebuild is already running.`
The service keeps serving the previous maps until the new ones are in place.

## 4. Read why a rebuild failed

```powershell
stack.ps1 viking-corrections logs -Target web -Tail 500
```

Each pass logs `Rebuilding corrections for <database> / <StosGroup> (<n> context(s)) into <folder>`, then the
builder's steps.

| Message | Cause | Fix |
|---|---|---|
| `Rebuild finished with errors: ...` (the menu, after the progress bar) | One or more sets failed; the text is the status's `last error`. | Read the log for the named volume and StosGroup (step 4). |
| `Section-correction rebuild failed for <database> / <StosGroup>.` | That set failed; the line's exception says why. Other volumes still ran. | Fix the cause, then rebuild that volume (step 3). |
| `Publisher exited <code> for <database> / <StosGroup>.` | The map builder failed. | Read the builder lines just above it. |
| `Skipping <database>: no annotation SQL mapping and no OData endpoint.` | Neither `AnnotationConnections__<database>` nor an OData endpoint in Identity. | [Add a volume to the services, step 6](https://connectomes.pitt.edu/how-to/add-a-volume-to-the-services.html). |
| `Skipping <database>: no assigned context has a VikingXML Endpoint.` | No context of the volume in Identity has a VikingXML URL. | Give the context its VikingXML ([Add a volume to the services](https://connectomes.pitt.edu/how-to/add-a-volume-to-the-services.html)). |
| `No assigned volume named '<name>'.` | The name is not an annotation database assigned to this service. | Assign it: [Add a volume to the services, step 6](https://connectomes.pitt.edu/how-to/add-a-volume-to-the-services.html). |
| `Rebuild could not start: ...` | Identity did not list the volumes. | Check `viking-identity`; see the next row. |
| `The correction service is not connected to Identity. Set the environment variables ...` | Identity settings are missing from the run env. | Set the variables the message names, then `stack.ps1 viking-corrections restart -Target web`. |
| `Cannot reach the correction service: ...` (from the menu) | The service process is not answering inside the container. | `stack.ps1 viking-corrections status -Target web` and the log. |
| `Corrections:RootDirectory is not configured.` | The compose file's `Corrections__RootDirectory` was overridden. | Remove the override. |

More: [Troubleshoot the server hosts](https://github.com/jamesra/connectomes-deploy/blob/main/guides/how-to/troubleshoot-server-hosts.md).
