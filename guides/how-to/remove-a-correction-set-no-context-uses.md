# Remove a correction set no context uses

Delete a volume's correction set for a StosGroup that no annotated volume asks for any
more, so programs that pick "the volume's set" cannot pick the stale one.

The section-correction service builds one set per volume and StosGroup and never deletes one. A set stays after
its group stopped being used, for example after
[switching the default transform](https://connectomes.pitt.edu/how-to/switch-a-volumes-default-transform.html), or an old `grid16` set on RC1. A stale
set gets in the way where a program uses "the volume's set" without naming a group: Sam2Trainer places neighbour
outlines with a volume's set only when it has exactly one. The Morphology export applies only the group named in its
`Corrections:StosGroup`, and no correction when that is empty. Removing a set changes no annotation and no image.

Steps marked **(changes servers; untested)** follow the code (Viking `dev`) but have not been run as written here.

## Before you start

- Shell access to the web host's Docker, or `stack.ps1` with the `web` target
  ([Stack commands](https://connectomes.pitt.edu/reference/stack-commands.html)).
- Read access to the volume's annotated volumes in the Identity management site.
- In the commands below, `RC1` is the volume's annotation database name (the folder the service writes), and
  `grid16` the set to remove.

## 1. List the sets (read-only)

```powershell
stack.ps1 viking-corrections exec -Service section-correction-service -Target web -- correction-menu
```

Choose `1`, then `3`. The status lists one row per published set:

```text
  Volume          StosGroup             Built (UTC)       Age
  RC1             grid16                2026-11-15 22:12  21d 0h ago
  RC1             SliceToVolume1        2026-12-06 02:34  19h 39m ago
```

A set whose Age keeps growing past the check interval while the others are rebuilt is a candidate: the service no
longer builds it. The menu is described in [Operate the section-correction service](operate-the-section-correction-service.md).

## 2. Check that nothing asks for it (read-only)

The set is unused only when every row below says so.

| Who | Where to look | Unused when |
|---|---|---|
| Correction service | Identity management site: **Volumes & Annotation servers >** the database lists its contexts; each context's **Registration** ([Switch the default transform](https://connectomes.pitt.edu/how-to/switch-a-volumes-default-transform.html), step 1) | No context names the group. A context showing `VikingXML default` uses the service's `Rebuild__StosGroups` setting, or if that is empty the volume's default group: neither may be the group. |
| Viking annotators | The volume's VikingXML: the `<StosGroup Name=...>` entries | The group is not in the file, so nobody can pick it under **Volume → Transform**. If it is listed, an annotator who picks it loses the correction shift once the set is gone. |
| Morphology export | `<site root>\<volume>\Export\appsettings.json`, `Corrections` block, on the IIS host | `StosGroup` names another group. (Empty: the export applies no correction at all; set it to the volume's default group.) |
| Sam2Trainer | The trainer's `data.corrections_root` reads the same folder | Nothing to check: with one set left, it starts using that set. |

If a context still names the group, the next rebuild makes the set again. Change that context first, or keep the set.

## 3. Copy the set off the service (changes servers; untested)

On the web host, copy the folder out of the container to a folder outside the corrections root:

% check: skip runs on the web host
```bash
docker cp <c>:/corrections/RC1/grid16 ~/correction-set-backups/RC1-grid16
```

`<c>` is the container name from `stack viking-corrections ps`. Do not rename the folder in place instead: the
service reads every folder under the volume and names a set by the group in its `manifest.json`, not by the folder
name, so `grid16.removed` would still be served, and so would `grid16.old` while `grid16` is missing.

## 4. Remove it (changes servers; untested)

```powershell
stack.ps1 viking-corrections exec -Service section-correction-service -Target web -- rm -r /corrections/RC1/grid16
```

The service watches the folder and drops the set from its list within a second or two; no restart.

## 5. Check the result

1. Run step 1 again. The row for `RC1` and `grid16` is gone; the other sets are unchanged.
2. Export one cell's morphology and read the newest `stdout_*.log` of the volume's export: it still loads the group
   in use (`Loaded service residual field <volume>/<group>`). How: [Switch the default transform](https://connectomes.pitt.edu/how-to/switch-a-volumes-default-transform.html), step 7.

To undo, copy the folder back into the root (`docker cp ~/correction-set-backups/RC1-grid16 <c>:/corrections/RC1/grid16`);
the service loads it again.

## Troubleshooting

| What you see | Cause | What to do |
|---|---|---|
| The row is back after the next rebuild | A context's Registration, `Rebuild__StosGroups` or the volume default still names the group | Step 2 |
| The row is still there after step 4 | The folder you removed was a copy under another name; or a `grid16.old` folder is left from an interrupted publish | List `/corrections/RC1` (`... exec ... -- ls /corrections/RC1`) and remove every folder whose `manifest.json` names the group |
| `No published correction set for volume '<volume>' StosGroup '<group>' on the correction service.` in the export log | The export's `Corrections:StosGroup` names the removed group | Set it to the group in use and recycle the pool |
| `Morphology positions are exported uncorrected: Corrections:StosGroup is not set.` in the export log | The export has no group set; not caused by the removal | Set `Corrections:StosGroup` to the volume's default group and recycle the pool |
| An annotator sees **Corrections: On** with offset `0.0x, 0.0y nm` | They picked the removed group under **Volume → Transform** | Pick the volume's default group |
