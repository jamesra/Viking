# Your first change to Viking: from clone to a tested fix

In about 30 minutes you will clone the Viking client, change one line of help text that annotators see, add the
changelog bullet that goes with it, run the tests that guard both, watch a test catch a mistake, and then throw the
change away.

Nothing here is committed or pushed, so you can follow it safely on any Windows PC. Each step links the how-to that
covers it in full; this page only walks you through once, in order.

You need Windows, git, the .NET 10 SDK and the .NET Framework 4.8 targeting pack
([Build and test the tools from source](../how-to/build-and-test-from-source.md#viking-client-net48)). You don't need
a server, an account or a volume.

## 1. Clone the client into a folder of your own

The Viking client that annotators install is built from the `Net4.8` branch of the Viking repository. Use a new
folder, not a checkout you already work in, so throwing the change away at the end cannot touch other work.

1. Open PowerShell in an empty folder with a short path (for example `C:\src`).
2. Clone the branch with its `gRPC_Protos` submodule:

   % check: skip clones the Viking repository (780 MB)
   ```powershell
   git clone -c core.longpaths=true --recurse-submodules -b Net4.8 https://github.com/jamesra/Viking.git Viking-Net4.8
   cd Viking-Net4.8
   ```

   `core.longpaths=true` lets git write the repository's longest file names, which pass Windows' 260-character limit
   when the folder path is long. `gRPC_Protos` is a submodule: the shared `.proto` files that define the gRPC
   messages the client and servers exchange. This tutorial does not touch it.

3. Check that the working tree is clean and the submodule is checked out:

   % check: skip needs the clone from step 2
   ```powershell
   git status --short
   git submodule status
   ```

You should see no output from `git status --short`, and one line for `gRPC_Protos` that starts with a space (not `-`
or `+`).

Before a real change, read the repository's `CLAUDE.md`: it lists the coding rules for this branch. Two of them apply
to this change: `help-entries` (help text lives next to its handler) and `user-changelog` (every change a user can see
gets a bullet).

## 2. Build and run the tests before you change anything

A test that already fails before your change would mislead you later, so start from a green run.

1. Build the client's core test project. It builds the client libraries it tests, including the Measure command:

   % check: skip needs a Viking Net4.8 checkout and Windows
   ```powershell
   dotnet build Clients/Viking/VikingCoreTests/VikingCoreTests.csproj
   ```

2. Run the help, key and changelog tests:

   % check: skip needs a Viking Net4.8 checkout and Windows
   ```powershell
   dotnet test Clients/Viking/VikingCoreTests/VikingCoreTests.csproj --no-build --filter "FullyQualifiedName~HelpCoverageTests|FullyQualifiedName~KeyBindingTests|FullyQualifiedName~HelpWindowLayoutTests|FullyQualifiedName~ChangelogTests"
   ```

You should see `0 Error(s)` at the end of the build (many warnings are normal) and a line starting `Passed!` with
`Failed: 0`.

## 3. Change the help text

The Measure command draws a line between two points and shows its length. The help bar under the viewer tells the
annotator what each mouse button does while it runs. You will reword the right-click line.

1. Open `Clients/Viking/MeasurementExtension/MeasureCommand.cs` in your editor.
2. Find the `MeasureHelp` list near the top of the class. Change the right-click line from:

   % check: skip one line of a C# file, shown before and after the edit
   ```csharp
   HelpEntry.For(HelpInput.RightClick, "Finish measuring"),
   ```

   to:

   % check: skip one line of a C# file, shown before and after the edit
   ```csharp
   HelpEntry.For(HelpInput.RightClick, "End the measurement"),
   ```

3. Save the file. Keep its Windows (CRLF) line endings; most Windows editors do.

The help text sits right beside `OnMouseDown`, the handler it describes, so the two change together. Why it works
this way: [Add a key, mouse gesture or help entry to a Viking command](https://github.com/jamesra/Viking/blob/Net4.8/guides/how-to/add-a-key-or-help-entry-to-a-viking-command.md).

## 4. Add the changelog bullet

Annotators read `VikingChangelog.md` in Viking under **Help > Change Log**. A change they can see, even a wording
change, gets a bullet in the same commit.

1. Open `VikingChangelog.md` at the repository root.
2. Find the newest `##` heading (the first one after the comment at the top; it names the version being built).
3. Add this line as the first bullet under it:

   % check: skip a changelog line, not a command
   ```text
   * **Measure: clearer right-click help.** The help bar now says **End the measurement** for a right click.
   ```

The rules for a bullet (bold summary, plain detail, developer notes in a comment) are on
[The Viking user changelog](https://github.com/jamesra/Viking/blob/Net4.8/guides/reference/the-viking-user-changelog.md).

## 5. Build and test your change

1. Build and run the same tests as in step 2:

   % check: skip needs a Viking Net4.8 checkout and Windows
   ```powershell
   dotnet build Clients/Viking/VikingCoreTests/VikingCoreTests.csproj
   dotnet test Clients/Viking/VikingCoreTests/VikingCoreTests.csproj --no-build --filter "FullyQualifiedName~HelpCoverageTests|FullyQualifiedName~KeyBindingTests|FullyQualifiedName~HelpWindowLayoutTests|FullyQualifiedName~ChangelogTests"
   ```

2. Look at exactly what you changed:

   % check: skip needs the clone from step 1
   ```powershell
   git diff --stat
   ```

You should see `Passed!` again, and the diff should list two files with three changed lines in all
(`2 insertions(+), 1 deletion(-)`). If `MeasureCommand.cs` shows hundreds of changed lines, your editor changed its
line endings; undo with `git restore Clients/Viking/MeasurementExtension/MeasureCommand.cs` and edit again.

## 6. Watch a test catch a mistake

The changelog's newest heading must name the version being built. Break that on purpose to see what a failure looks
like.

1. In `VikingChangelog.md`, change the version number in the newest heading to `0.0.1` and save. Leave the rest of
   the heading as it is.
2. Run only the changelog tests. They read the file from the checkout, so no build is needed:

   % check: skip needs a Viking Net4.8 checkout and Windows
   ```powershell
   dotnet test Clients/Viking/VikingCoreTests/VikingCoreTests.csproj --no-build --filter "FullyQualifiedName~ChangelogTests"
   ```

   You should see `Failed TheShippedChangelogHasAHeadingAndBulletsPerVersionNewestFirst` and a message ending
   `the newest heading is the version being built; rename it when Viking.csproj's version changes`.

3. Put the version number back, save, and run the command again. You should see `Passed!`.

Every guard test and its failure message is listed on
[Viking repository checks in the client tests](../reference/viking-repository-checks-in-the-client-tests.md) and
[The Viking user changelog](https://github.com/jamesra/Viking/blob/Net4.8/guides/reference/the-viking-user-changelog.md#viking-changelog-failures).

## 7. See it (optional)

Two ways to see the new text:

- Without starting Viking: render the help window to a PNG, as in
  [Preview a WPF dialog or help control without starting Viking](../how-to/preview-a-wpf-dialog-or-help-control-without-starting-viking.md).
- In Viking: build the client with `dotnet build Clients/Viking/Viking/Viking.csproj`, start
  `Clients/Viking/Viking/bin/Debug/net48/Viking.exe`, open RC1 as in
  [Your first Viking session](https://connectomes.pitt.edu/tutorials/first-viking-session.html), and choose **Measurement → Measure Line**. The help bar should list **End the measurement** for a right click.

## 8. Throw the change away

1. Undo both edits:

   % check: skip needs the clone from step 1
   ```powershell
   git restore VikingChangelog.md Clients/Viking/MeasurementExtension/MeasureCommand.cs
   git status --short
   ```

2. When you no longer need the folder, close Viking and your editor and delete it.

You should see no output from `git status --short`.

## What you did, and what a real change adds

You changed something an annotator sees, recorded it for them, and ran the tests that guard both. A real change goes
on from step 5:

1. Commit on `Net4.8` with the code and the changelog bullet together, and push. There are no feature branches or pull
   requests ([Build and test the tools from source](../how-to/build-and-test-from-source.md)).
2. If the same code exists in Viking `dev`, copy the fix there as its own commit
   ([Port a Net4.8 client fix to dev](../how-to/port-a-net48-client-fix-to-dev.md)). Help entries are `Net4.8` only.
3. Pushing does not reach annotators. A Viking Test build and then a signed release do
   ([From a commit to a running service](../explanation/from-a-commit-to-a-running-service.md)).

Next: [How Nornir, Viking and Sam2Trainer fit together](../explanation/how-nornir-viking-and-sam2trainer-fit-together.md),
to see which other repositories a bigger change can reach, and
[Write a Viking client unit test](../how-to/write-a-viking-client-unit-test.md), for a change that needs a test of its
own.

## Troubleshooting

| What you see | Cause | Fix |
|---|---|---|
| `error: unable to create file ...: Filename too long`, then `fatal: unable to checkout working tree` | The clone was made without `core.longpaths` in a folder with a long path. | In the clone, run `git config core.longpaths true`, then `git restore --source=HEAD --staged --worktree :/` and `git submodule update --init`. |
| `A compatible .NET SDK was not found` | The SDK named in `global.json` (10.0) is not installed. | Install it. |
| Build fails with a file locked (`MSB3027`, `MSB3021`) | A `Viking.exe` you started holds the build output. | Close Viking and build again. |
| `git diff --stat` shows hundreds of lines in one file | The editor rewrote the file's line endings. | `git restore` that file and edit it again with CRLF kept. |
| The changelog tests report `Inconclusive` | They found no `VikingChangelog.md` above the test binaries. | Run `dotnet test` from inside the clone. |
