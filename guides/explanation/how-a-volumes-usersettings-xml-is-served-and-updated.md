# How a volume's UserSettings.xml is served and updated

Where Viking gets a volume's annotation hotkeys and create-structure actions, when it downloads them again, and
what an operator's edit on the server does to annotators' computers.

`UserSettings.xml` decides what a key press makes: in the repository copy **R** starts a ribbon synapse (type 73)
drawn as an open curve, **F4** toggles the `In Progress` tag, and so on. Two annotators with different copies press the same key and record
different structure types or tags, so the copy each client holds matters for the labels in the database, not only for
convenience.

## Three copies

| Copy | Where | Who reads it |
|---|---|---|
| Repository | `Clients/Viking/WebAnnotation/UserSettings.xml` in Viking `Net4.8` (and `dev`) | The client tests and the [keyboard shortcuts page](https://connectomes.pitt.edu/reference/viking/client/shortcuts.html). **Not** the running client: no build or installer ships it. |
| Server | The file the volume's VikingXML names, on any web server | Viking, once per volume open, when its cached copy is stale |
| Client cache | `%LOCALAPPDATA%\Viking\Cache\<volume>\WebAnnotation\UserSettings.xml` ([Viking's local files](https://connectomes.pitt.edu/reference/vikings-local-files.html)) | The running client, for every key press |

An operator's change reaches annotators only through the server copy. A commit to the repository copy changes the
tests and the docs, not what anyone's keys do.

## How the VikingXML names the server copy

The VikingXML `Volume` element may hold one element:

```xml
<Volume Name="RC1">
  <DefaultWebAnnotationUserSettings Uri="https://web-server/RC1/UserSettings.xml" />
  <VolumeToEndpoint Name="RC1" Endpoint="https://web-server/RC1/Annotation/Service.svc" />
</Volume>
```

- `Uri` must be an absolute URL. An element without `Uri` makes the annotation module fail to start: the log shows
  `Failed to initialize` with
  `The <DefaultWebAnnotationUserSettings> element under the <Volume> element is missing the uri attribute.`, and the
  volume opens with images but no annotations.
- Without the element, Viking logs
  `The Volume element has no <DefaultWebAnnotationUserSettings>; using the default user settings.` and uses a
  fallback address built into the client (`UserSettingsUri`).
  On 2026-12-06 RC1's `SliceToVolume.VikingXML` had no such element, and the fallback file differed from the
  repository copy, so the shortcuts page and RC1 clients disagree ([RC1's keys](how-a-volumes-usersettings-xml-is-served-and-updated.md#rc1-keys)).
- `CreateVikingXML` does not write the element: keep it in the volume's `About.xml` ([How About.xml works](https://connectomes.pitt.edu/explanation/how-about-xml-works.html)).

## When Viking downloads it

Viking loads the file while it opens the volume, before the annotation store starts, and waits at most 10 seconds.

The named file and the fallback take the same path:

```mermaid
flowchart TB
  accTitle: How Viking picks and refreshes UserSettings.xml
  accDescr: When a volume opens, Viking uses the Uri the VikingXML names, or the fallback Uri if it names none. With no cached file it downloads one. With a cached file it sends a HEAD request and downloads again only if the server's Last-Modified is later than the cached file, the header is missing or the request failed, and then loads the cached file.
  A["Volume opens"] --> B{"VikingXML names a Uri?"}
  B -- yes --> U["Use that Uri"]
  B -- no --> V["Use the fallback Uri"]
  U --> C{"Cached file exists?"}
  V --> C
  C -- no --> G["Download"]
  C -- yes --> D["HEAD request to the Uri"]
  D --> E{"Server Last-Modified<br/>after the cached file's<br/>write time?"}
  E -- "no" --> L["Load the cached file"]
  E -- "yes, no header,<br/>or request failed" --> G
  G --> L
```

- **The test is a date, not a content check.** The cache is fresh when the server's `Last-Modified` is not later than
  the cached file's write time. Downloading writes the file, so its write time is the download time.
- **A failed download keeps the old copy.** If the server is down, Viking loads the cached file it has.
- **An unreadable cache is replaced.** If the cached file cannot be parsed (not XML, or not a `UserSettings`
  document), Viking downloads the server copy once more and loads that. If that copy cannot be parsed either, Viking logs
  `The downloaded user settings (<Uri>) could not be read; annotation hotkeys are off: ...` and opens the volume with
  its annotations but no hotkeys.
- **Timeout.** After 10 seconds Viking logs `LoadUserPreferences timed out during initialization.` and opens the
  volume without hotkeys; the next key press starts the load again, and keys work once it finishes.
- **The fallback is refreshed like a named file.** It is downloaded again when the server copy is newer, and a deleted
  cached copy is downloaded again.

## What an operator's change does

| Operator action | Effect on annotators |
|---|---|
| Edit the server file in place (the web server reports the edit time as `Last-Modified`) | Each client downloads it the next time it opens the volume. Clients with the volume open keep the old keys until they reopen it. |
| Copy a file in with its old timestamp kept (`cp -p`, `robocopy` defaults, an archive restore) | Clients whose cached copy is newer than that timestamp keep their copy. Touch the file after copying (`touch UserSettings.xml`). |
| Add `<DefaultWebAnnotationUserSettings Uri=...>` to a volume that had none | The cached fallback copy is compared with the named file's date, so a client downloads it only if it is newer than that copy. Touch the named file when you add the element. |
| Edit the fallback file | Each client downloads it the next time it opens such a volume, as for a named file. The fallback serves every volume without a `Uri`; to change one volume, name a `Uri` instead. |
| Commit to the repository copy only | Nothing on any client. The shortcuts page changes after the next site build. |
| Give an action an `AnnotationType` Viking does not know (a misspelling such as `Circel`), or give a create action `Polygon`, `Polyline`, `Point` or `Ellipse` | The key shows a **Shortcut** warning naming the action and does nothing else; a create action can place only `Circle`, `OpenCurve`, `ClosedCurve` or `CurvePolygon`. |
| Write `SetValueToUsername="1"` on a `ToggleStructureTagCommandAction` | The tag gets the annotator's user name, as `Value="@Username"` does. |
| Give two actions the same `Name` | A hotkey naming it runs the first of them; the second is never used. |
| Serve a file that cannot be parsed (broken XML, wrong root element or namespace) | Each client that downloads it overwrites its good cached copy, fails to read it, downloads it again and fails again. It then opens the volume with annotations but no hotkeys. Validate first (below). |

Before publishing an edited file, validate it against the schema the client uses: the
`UserSettingsSchemaTests.DefaultUserSettingsXmlIsValidPerSchema` test does that for the repository copy, so the
safe path is to change the repository copy, run that test
([Viking repository checks in the client tests](../reference/viking-repository-checks-in-the-client-tests.md)), and
publish the same file to the server. How to add a new key or action to the schema:
"A per-volume hotkey or action" in [Add a Viking user setting or preference end to end](https://github.com/jamesra/Viking/blob/Net4.8/guides/how-to/add-a-viking-user-setting-or-preference.md).

(rc1-keys)=
## RC1's keys that differ from the repo file

RC1 uses the fallback file (checked 2026-12-06; the file was last changed 2026-09-24). These bindings differ from the
repository copy, which the [keyboard shortcuts page](https://connectomes.pitt.edu/reference/viking/client/shortcuts.html) lists. Five of RC1's
keys never fire in any current Viking: Viking handles the key itself before it reads the file, or an earlier line of
the file binds the same key. Without a working key, add a structure tag in the properties window
([Label, tag and note a structure](https://connectomes.pitt.edu/how-to/label-tag-and-note-a-structure.html)) and place a structure as in
[Place a structure type that has no key](https://connectomes.pitt.edu/how-to/place-a-structure-type-that-has-no-key.html).

| Action | RC1's file | Repository file |
|---|---|---|
| Toggle `In Progress` tag | **F6**: never fires (F6 opens the favorite structure types) | **F4** |
| Toggle `Check` tag | **F7**: never fires (F7 opens the Structure Type Manager) | **Shift+F4** |
| IPL-GCL Boundary (235) | **Ctrl+Z**: never fires (Ctrl+Z undoes the last annotation edit) | **Ctrl+Shift+I** |
| Toggle `Cell Morphology Region Boundary` tag | **Shift+R**: never fires (toggles `Ribbon`, listed first) | **Ctrl+Shift+R** |
| Toggle `Study Specific Marker` tag | **Shift+M**: never fires (toggles `mNTA`, listed first) | **Ctrl+Shift+M** |
| Multivesicular body (225), **V** | Starts a line | Starts a circle |
| Cilium (183), **I** | Starts a line | Starts a circle |

## Jotunn on `dev`

Jotunn reads the same element and file through `UserSettingsHotkeys.LoadAsync`
(`Clients/Viking/WebAnnotation/Tools/UserSettingsHotkeys.cs` on `dev`), with its own cache folder.

## Related pages

- [Add a key, mouse gesture or help entry to a Viking command](https://github.com/jamesra/Viking/blob/Net4.8/guides/how-to/add-a-key-or-help-entry-to-a-viking-command.md):
  command keys, which come before these hotkeys.
- [Viking's local files](https://connectomes.pitt.edu/reference/vikings-local-files.html): the rest of the volume cache.
- [Annotation conventions](https://connectomes.pitt.edu/explanation/annotation-conventions.html): what the default actions and tags mean.
