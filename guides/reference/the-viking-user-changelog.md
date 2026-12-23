# The Viking user changelog

The rules for `VikingChangelog.md`, the list of changes Viking shows its users, and the tests that check it.

Annotators learn from it what changed in the tool they trace with: a fix that moves where an outline is saved, a new
hotkey, a dialog that works differently. A change they are not told about can look like a tracing mistake, or go
unused.

## Two files, one per client

Both branches keep `VikingChangelog.md` at the repository root:

| Branch | Client it describes | Version from |
|---|---|---|
| `Net4.8` | The WCF Viking client annotators install | `Viking.csproj` on `Net4.8` |
| `dev` | The gRPC Viking client and Jotunn (no user release) | `Viking.csproj` on `dev` |

The two files are separate, with separate version numbers. The rules are the `user-changelog`
rule (`.cursor/rules/user-changelog.mdc`) on each branch. The `Net4.8` rule adds the Viking Test and folding rules
below; the `dev` rule does not have them.

This site shows the `Net4.8` file as the [change log](https://connectomes.pitt.edu/reference/viking/client/changelog.html), copied at each build.

## Where users see it

- `Viking.csproj` copies the file beside `Viking.exe`, so every install carries it.
- **Help > Change Log** shows it at any time.
- The first time each version starts, Viking shows it under the title "Viking Change Log: what's new in *version*" (**Help > Change Log** titles it "Viking Change Log"). Each version
  writes its own `ChangelogShown` marker in the user's local application data folder, so going back to an older
  version does not show it again. If the marker cannot be written, the changelog is not shown at start.

## File layout

- A `# Viking changelog` title, then an HTML comment for developers: the committed version, the last Viking Test
  build, and which test builds were folded into which release.
- One `## <version> — <date or "not yet released">` heading per version, newest first. When a version ships, the date
  is followed by its channel: `(Viking Test, unsigned)` or `(release)`.
- Under each heading, a bulleted list. A folded release section may group its bullets under `###` subheadings named
  for what an annotator does (for example `### Tracing`).

## Writing a bullet

- Add the bullet in the same commit as the change, to the newest section. A change counts when a user could see or
  do something differently: behaviour, a fix they could notice, a hotkey, menu, dialog, preference or default. On
  `dev`, server changes count when users see them in the client.
- Start with a bold summary of 2 to 7 plain words. A fix keeps `Fix:` inside the bold. Then the detail as plain text
  that does not repeat the summary:

  % check: skip a changelog line, not a command
  ```text
  * **Fix: Capture Screen when zoomed in.** **Capture Screen** (Commands menu) showed an error …
  ```

- Name menus, buttons, hotkeys and preferences as Viking shows them.
- Developer notes (class names, causes, decision ids) go in an HTML comment `<!-- … -->` after the bullet. Viking
  does not show comments. Internal refactors and build changes get no bullet.

**Markdown Viking can show** (`ChangelogMarkdown.cs`): `#` headings, `*` or `-` bullets (indent two spaces to nest),
paragraphs, lines that continue the bullet above, `**bold**`, `*italic*` (which may hold bold), `` `code` `` and
`[text](https://…)` links. A lone `*` with a space after it (`Num *`) stays text. Only http and https links open; a
link into the repository shows as plain text. Anything else shows as written.

## Version headings

The newest heading must be the version being built: the first three parts of `ApplicationVersion` in
`Clients/Viking/Viking/Viking.csproj`. When that version changes, rename the newest heading.
`DeployVelopack.ps1` raises the version after a production deploy, so the step after it renames the heading to the
new version with "not yet released".

(viking-changelog-folding)=
## Test-only bugs and folding (`Net4.8`)

**Marker.** A fix for a bug that a Viking Test build introduced, and that no signed release ever had, ends its bullet
line with a marker naming the first test version that had the bug:

% check: skip a changelog line, not a command
```text
* **Fix: …** … <!-- test-regression: 1.2.133 -->
```

The bullet still shows in Viking Test builds and in the `#betatest` announcement, because test users had the bug. If
you cannot tell where the bug came from, leave the marker off.

**Folding.** Before a signed release is packed, the sections since the last signed release become one
`## <version> — <date> (release)` section, written for people who did not run the test builds:

1. Drop every bullet with a `test-regression` marker.
2. Where a later bullet changes something an earlier one added, write one bullet with the final behaviour.
3. Keep the developer comments.
4. Delete the folded test sections, and record in the top comment which test builds were folded into which release.
   The old sections stay in git history.

## `ChangelogTests`

In `Clients/Viking/VikingCoreTests/ChangelogTests.cs` on both branches; they run with the client tests
([Build and test the tools from source: Viking client](https://github.com/jamesra/Viking/blob/dev/guides/how-to/build-and-test-from-source.md#viking-client-net48)). To run only these:

% check: skip needs a Viking Net4.8 checkout and Windows
```powershell
dotnet test Clients/Viking/VikingCoreTests/VikingCoreTests.csproj --filter "FullyQualifiedName~ChangelogTests"
```

| Test | Checks | Branches |
|---|---|---|
| `HeadingsBulletsAndContinuationLinesAreRead` | The parser reads headings, bullets, nesting and continuation lines. | both |
| `CommentsAreNotShown` | HTML comments are left out. | both |
| `BoldCodeAndWebLinksAreStyled` | Bold, code and web links are styled; repository links are plain text. | both |
| `ItalicMayHoldBoldAndALoneStarStaysText` | Italic may hold bold; a lone `*` stays text. | `Net4.8` |
| `TheShippedChangelogShowsNoStrayStars` | No text outside code in the real file shows `**` (unpaired bold). | `Net4.8` |
| `TheChangelogIsShownOnlyTheFirstTimeAVersionStarts` | The first-start marker works once. | both |
| `TheShippedChangelogHasAHeadingAndBulletsPerVersionNewestFirst` | Every `##` version heading has at least one bullet, and the newest heading starts with the `ApplicationVersion` in `Viking.csproj` followed by a space. On `Net4.8` it also needs more than 10 version headings. | both |
| `TestRegressionFixesAppearOnlyInVikingTestSections` | Every `test-regression` marker in the real file is in a `(Viking Test` section, names a three-part version, and names a version earlier than its section. | `Net4.8` |
| `TestRegressionMarkersAreCheckedPerSection` | The marker check above catches each of its three faults. | `Net4.8` |

The tests find the file by walking up from the test binaries to the first folder that holds `VikingChangelog.md`. If
none is found, the file tests are inconclusive rather than failed.

(viking-changelog-failures)=
## Failure messages

| Message | Fix |
|---|---|
| `the newest heading is the version being built; rename it when Viking.csproj's version changes` | Rename the newest `##` heading to the `ApplicationVersion` in `Viking.csproj` (first three parts). |
| `unpaired bold: <text>` | Close the `**` in that line, or put the stars in `` `code` ``. |
| `version "<heading>" has no bulleted list` | Add a bullet under that heading, or merge the heading into the next one. |
| `"<heading>" is not a Viking Test build but holds a test-regression bullet: <line>` | Fold properly: drop that bullet from the release section. |
| `test-regression marker "<text>" is not a version: <line>` | Write the version as `X.Y.Z`. |
| `test-regression <version> is not earlier than "<heading>": <line>` | Name the earlier test build that introduced the bug, or drop the marker if the bug was not test-only. |

## Related pages

  sections folded.
- [Change log](https://connectomes.pitt.edu/reference/viking/client/changelog.html): the `Net4.8` file as users see it.
