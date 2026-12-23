# Port a `Net4.8` client fix to `dev`

Copy a fix from the Viking `Net4.8` branch (the WCF client annotators run) to `dev` (the gRPC client, Jotunn and
the servers) as a new commit, tested on `dev`.

Why the shared code exists twice and when a fix cannot be ported alone:
[Shared C# libraries across `dev` and `Net4.8`](../explanation/shared-csharp-libraries-across-dev-and-net48.md). This
page is the procedure. The worked example is the real port of `Net4.8` 766491e04 ("Flag sections registered through a
failed .stos") to `dev` 864e0d75f, which adds `Volume.RecordStosChainFailures`. Without it, a `dev` tool can save
annotations on a section whose transform chain is broken and write wrong volume positions.

You need both checkouts side by side ([Build and test the tools from source](build-and-test-from-source.md)). Both
fetch from the same GitHub repository, so a `Net4.8` commit hash is readable from the `dev` checkout.

## Steps

Run every command in the `dev` checkout (`D:\src\git\Viking` on the [dev box](https://connectomes.pitt.edu/reference/host-layout.html#dev-box)).

1. Fetch the other branch and look at the commit:

   % check: skip needs a Viking dev checkout
   ```bash
   git fetch origin Net4.8
   git show --stat 766491e04
   ```

   766491e04 changes six files: four of code and tests, plus `Clients/Viking/Viking/Viking.csproj` and
   `VikingChangelog.md`.

2. Leave out the files each branch keeps for itself. Never port:

   | File | Why |
   |---|---|
   | `Clients/Viking/Viking/Viking.csproj` (version) | Each branch has its own version number. |
   | `VikingChangelog.md` | Each branch has its own changelog ([The Viking user changelog](https://github.com/jamesra/Viking/blob/Net4.8/guides/reference/the-viking-user-changelog.md)). |
   | WCF calls (`WebAnnotation` stores, SQL geometry types) | `dev` talks gRPC; rewrite them for the gRPC stores. |

3. Check that the rest applies. Name the paths to copy:

   % check: skip needs a Viking dev checkout
   ```bash
   git diff 766491e04^ 766491e04 -- Clients/Viking/NGVV Clients/VolumeModel Clients/VolumeModelTests | git apply --check -v
   ```

   For 766491e04 every hunk applies, with line offsets (`Hunk #1 succeeded at 1039 (offset 35 lines)`). If you get
   `No such file or directory`, the code the fix builds on is not on `dev`: stop, and see
   [Fixes that need other code first](../explanation/shared-csharp-libraries-across-dev-and-net48.md).
   The quantized-section fix fda771fb5 is the example: `Clients/VolumeModel/CrushInfo.cs` does not exist on `dev`.

4. Apply it:

   % check: skip needs a Viking dev checkout
   ```bash
   git diff 766491e04^ 766491e04 -- Clients/Viking/NGVV Clients/VolumeModel Clients/VolumeModelTests | git apply
   ```

   Don't use `git apply --3way` in a checkout other sessions share: a conflict leaves unmerged index entries that
   block them. If step 3 reported a failed hunk, leave that file out of the path list and make its change by hand,
   toward `dev`'s own client; note what you adapted for the commit message.

5. Run the tests the fix brought, on every target framework (`VolumeModelTests` targets `net48` and `net9.0`):

   % check: skip needs a Viking dev checkout and Windows
   ```powershell
   dotnet test Clients/VolumeModelTests/VolumeModelTests.csproj --filter "FullyQualifiedName~StosChainFailure"
   ```

   Expect `Passed: 2` for each framework.

6. Build both solutions, then run the test projects of every project you touched:

   % check: skip needs a Viking dev checkout and Windows
   ```powershell
   dotnet build Clients/Viking.sln
   dotnet build Everything.sln
   ```

   The help checks (`HelpCoverageTests`, `KeyBindingTests`) exist only on `Net4.8`; `dev` runs a subset of the
   hotkey and preference checks
   ([Viking repository checks in the client tests](../reference/viking-repository-checks-in-the-client-tests.md)),
   so a port of UI code is only partly checked by them on `dev`. If the port adds or moves a project reference, run
   [Viking's architecture tests](../reference/vikings-architecture-tests.md).

7. Add a `dev` changelog bullet if a gRPC Viking or Jotunn user can see the change: the `dev` `user-changelog` rule asks
   for it in the same commit, under `dev`'s own newest heading. Copy the wording from the `Net4.8` bullet, not its
   heading.

8. Stage by path and commit. The subject is the `Net4.8` subject with the port in brackets:

   % check: skip a commit message, not a command
   ```text
   Flag sections registered through a failed .stos (port of Net4.8 766491e04, D-FaultedStosLoad)

   <What the fix does, in two or three sentences.>
   <What was adapted for dev, if anything; the tests run and their counts, for example
   "DefaultVolumeTransformTests: 4/4 on net9.0 and net48".>
   ```

   Use the short hash from `Net4.8`. Keep any decision id the original carries. A port in the other direction says
   `(port of dev <hash>)`, as in `Net4.8` a59618904.

9. Push `dev`, then check the port is findable:

   % check: skip needs a Viking dev checkout
   ```bash
   git push origin dev
   git log origin/dev --grep='port of Net4.8 766491e04' --format='%h %s'
   ```

## When the port changes server code

On `dev`, `VolumeModel` is also built into the section correction builder
(`Servers/SectionCorrectionBuilder/SectionCorrectionBuilder.csproj`), and `AnnotationInterfaces` into the gRPC types.
A port that touches them reaches users only after that server is redeployed, not just after a client release:
[From a commit to a running service](../explanation/from-a-commit-to-a-running-service.md).

## Troubleshooting

| Message | Cause | Fix |
|---|---|---|
| `error: patch failed: Clients/Viking/Viking/Viking.csproj:12` | The whole commit was applied, including the version bump. | Name the paths in step 3; leave out the version and changelog. |
| `error: patch failed: VikingChangelog.md:11` | As above, for the changelog. | Write a `dev` bullet by hand (step 7). |
| `error: Clients/VolumeModel/CrushInfo.cs: No such file or directory` | The fix needs code `dev` does not have. | Port that code first, or leave the fix for later and say so to the owner. |
| `fatal: bad revision '766491e04^'` | `Net4.8` not fetched. | `git fetch origin Net4.8`. |

## Related pages

- [Make a change that spans repositories](make-a-cross-repo-change.md#change-viking-client-code): the order of
  commits across repositories.
- [Shared C# libraries across `dev` and `Net4.8`](../explanation/shared-csharp-libraries-across-dev-and-net48.md):
  how to list fixes still waiting to be ported.
