# SectionCorrectionBuilder command line

Every option of `SectionCorrectionBuilder`, the lines it prints, and its exit codes.

`SectionCorrectionBuilder` builds a volume's correction set for one or more StosGroups, from the
annotation database and the volume's VikingXML, and writes it to a folder. The section-correction service
runs the same code for every volume assigned to it
([Operate the section-correction service](../how-to/operate-the-section-correction-service.md)); the command line
is for building a set by hand, for example to look at one before the service publishes it. It only reads the
database and the volume; it writes files only under `--output` and `--cache`.

> **Warning:** Pointing `--output` at the folder the service publishes from (`/corrections/<database>` in its container) replaces
> the maps Viking straightens cells with. Use a folder of your own unless that is what you want.

## Build and run

From the Viking repository on branch `dev` ([Build and test from source](../how-to/build-and-test-from-source.md)):

```powershell
dotnet build Servers/SectionCorrectionBuilder -c Release
```

The program is `Servers\SectionCorrectionBuilder\bin\Release\net10.0\SectionCorrectionBuilder.exe`. A run looks
like this (replace the connection string and the folders):

```powershell
$env:ANNOTATION_CONNECTION = "Server=<sql server>;Database=RC1;Trusted_Connection=True"
.\SectionCorrectionBuilder.exe --volume https://storage2.connectomes.pitt.edu/RC1_Crush/SliceToVolume.VikingXML `
    --output D:\Temp\corrections\RC1 --stos-groups SliceToVolume1 --cache D:\Temp\corrections-cache
```

## Options

| Option | Default | What it does |
|---|---|---|
| `--connection` | `ANNOTATION_CONNECTION`, else `ConnectionStrings__AnnotationConnection` | SQL Server connection string of the volume's annotation database. Read only. |
| `-v`, `--volume` | Required | The VikingXML address (HTTPS) or path. The `.stos` files and the damaged-section list are read through it. |
| `-o`, `--output` | Required | Parent folder: each group is written to `<output>/<StosGroup>/`. |
| `--stos-groups` | The volume's default transform | Groups to build, separated by commas or semicolons. Without it: `DefaultStosGroup` if that group loads, else the first group in the VikingXML ([Which transform each consumer uses](https://connectomes.pitt.edu/reference/which-transform-each-consumer-uses.html)). A volume with no transforms, or a default of `None`, gets one set named `None` built through the identity transform. |
| `--cache` | `SectionCorrectionBuilder` in the system temporary folder | Where the volume's `.stos` files are kept between runs (`<cache>/<volume>/StosZip/<StosGroup>/`). A cached file is replaced when the server's copy has different contents, and stamped with the time it was replaced. |
| `--force` | off | Rebuild every group even when nothing looks changed. It does not refresh the `--cache` folder. |
| `--skip-quiver` | off | Write no previews (`preview/<z>.quiver.svg`, `preview/index.png`). Without it, an unchanged group still gets any missing previews. |
| `--min-locations` | `3` | Leave out structures with fewer locations. Values below 1 count as 3. Changing it rebuilds the set. |
| `--display-pitch-nm` | `1000` | Spacing of the arrows in the previews. The maps themselves do not change. |
| `--volume-url` | empty | Stored in the manifest as `volume_url`. The service stores the VikingXML address it read. |
| `--help`, `--version` | | Print the help or `SectionCorrectionBuilder <version>+<commit>`. |

The service's settings for the same options: `Corrections__CachePath` (`--cache`), `Rebuild__Force` or the menu's
`y` (`--force`), `Rebuild__SkipQuiver`, `Rebuild__MinLocations`, and the context's **Registration** or
`Rebuild__StosGroups` (`--stos-groups`). The service also waits `Rebuild__QuietMinutes` after the newest edit before
it rebuilds a changed set; the command line has no quiet period and rebuilds at once.

## When a group is rebuilt

Without `--force`, a group whose `<output>/<StosGroup>/manifest.json` exists is rebuilt only when something it was
built from changed. The manifest records, for each section, the annotations' row count, newest edit and links, and
the `.stos` file's type and time. The reason is printed as `<StosGroup>: rebuilding (<reason>)`:

| Reason | Cause |
|---|---|
| `forced` | `--force` |
| `nothing published yet` | No manifest in the group's folder |
| `<n> sections changed (<list>)` | Annotations or links of those sections changed, or their `.stos` file has another time or type |
| `builder version <old> -> <new>` | The set was built by an older builder (the current one is 3) |
| `published set has no section fingerprints` / `published set has no provenance` | The manifest is from an older builder |
| `existing set predates the joint registration fit` | Built by the earlier per-section method |
| `min locations <old> -> <new>` | `--min-locations` changed |
| `lattice parameters changed` | The fit's grid spacing or kernel radius changed (a new build) |
| `damaged sections changed` | The volume's list of damaged sections changed |
| `could not read existing manifest (<message>)` | The manifest is unreadable |

A `.stos` file restored with an older time also counts as changed: the cache replaces it and stamps it with the
current time. In builds before 2026-12-06 it counts only once the cache holds it; see `--cache` above.

## Lines it prints

In the order they appear. `<g>` is the StosGroup.

| Line | Means |
|---|---|
| `Scale XY=<x> <units>  Z=<z> <units>` | The database's scale, read first. |
| `Loading volume <address>` | Reading the VikingXML and its `.stos` files. |
| `Damaged sections: <n> (<list>).` / `Damaged sections: none listed under <folder>.` | Sections whose pairs Nornir left out ([Handle damaged and missing sections](https://connectomes.pitt.edu/how-to/handle-damaged-and-missing-sections.html)); they correct no other section. |
| `Damaged sections: ...; building without them.` | The volume's `VolumeData.xml` files could not be read; every section is treated alike. |
| `<volume>: mosaic-only; publishing section corrections through the identity transform.` | No slice-to-volume group; the set is named `None`. |
| `<g>: <n> sections with annotations, newest edit <time>` | The fingerprints were read. |
| `<g>: unchanged since the last publish (<time>); skipping. Use --force to rebuild.` | Nothing changed (with `--skip-quiver`). |
| `<g>: unchanged since the last publish (<time>); previews present. Use --force to rebuild.` / `...; wrote <n> missing previews.` | Nothing changed; previews checked. |
| `<g>: rebuilding (<reason>)` | See the table above. |
| `<g>: mapping mosaic → volume and solving the joint registration field` | Annotations are mapped through the group and fitted. |
| `<g>: <n> locations skipped (stos could not map them).` | Locations outside their section's transform. |
| `<g>: no stos for section(s) <list>; their annotations map through identity.` | Sections with annotations that the group does not place. |
| `<g>: joint registration: ...` | The fit's progress and chosen weights. |
| `<g>: <n> structures, <t> process triples, spatial <s> ridge <r>, held-out second difference <a> -> <b> nm` | The fit's result: the median kink along held-out processes before and after correction. `(identity published)` when correcting would not help. |
| `  Z=<z> gridSquares=<n> annotationVotes=<v> median\|r\|=<d>nm` | One line per section: how much of it the map covers and its median shift. |
| `<g>: writing quiver previews` | Without `--skip-quiver`. |
| `<g>: left previous publish at <folder>.old` | The new set is live; the old one could not be deleted. |
| `<g>: published <n> sections to <folder>` | Done for this group. |

The new set is written to `<folder>.staging`, then swapped in: the old set is moved to `<folder>.old` and back if
the swap fails, so a reader never sees half a set.

## Files it writes

| Path | Holds |
|---|---|
| `<output>/<g>/manifest.json` | The group, `volume_url`, builder version, provenance (built time, settings, fit scores, damaged sections) and each section's fingerprint |
| `<output>/<g>/<z>.vfield.npz` | One section's correction map |
| `<output>/<g>/preview/<z>.quiver.svg`, `preview/index.png` | Arrows of each section's map, and a contact sheet |
| `<cache>/<volume>/` | The cached `.stos` files |

## Exit codes

| Code | When |
|---|---|
| 0 | Every group was built or found unchanged. |
| 1 | An option could not be parsed or a required one is missing (`Required option 'v, volume' is missing.`); also after `--help` and `--version`. |
| 2 | `Set --connection, ANNOTATION_CONNECTION, or ConnectionStrings__AnnotationConnection.`, or an empty `--volume` or `--output` (`--volume is required.`, `--output is required.`). |
| Other | An unhandled error (database, network, a `.stos` that does not parse); the .NET runtime prints the exception. Groups already published stay published. |
