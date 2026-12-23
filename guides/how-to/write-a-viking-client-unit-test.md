# Write a Viking client unit test

Add an MSTest test to a Viking client test project that passes alone, in the full run and on every target framework,
without a server, a graphics card or files outside a temp folder.

Neither Viking branch has CI, so your own test run is the only check before annotators get the build. A test that
fails now and then, or that passes because it compared nothing, lets a bug through to the tool people trace with.

Which project covers which library, its target frameworks and how to run a subset:
[Viking client test projects on each branch](../reference/viking-client-test-projects-on-each-branch.md). The
examples below are on `Net4.8`.

## Steps

1. **Put the test in the project of the code it tests**, in a file named `<Thing>Tests.cs`, namespace = project name
   (`WebAnnotationTests`, `VikingCoreTests`). Internal members are visible to the matching test project:

   | Library | Test project that sees its internals |
   |---|---|
   | `WebAnnotation`, `WebAnnotationWPFControls` | `WebAnnotationTests` |
   | `VikingCore` (`Clients/Viking/NGVV`) | `VikingCoreTests`, `VikingTests` |
   | `Common` | `CommonTests` |
   | `VolumeModel` | `VolumeModelTests` |
   | `LocalBookmarks` | `LocalBookmarksTests` |

2. **In `WebAnnotationTests`, list the file in the project.** `WebAnnotationTests.csproj` sets
   `EnableDefaultCompileItems` to `false`, so a file without a line like this is never built and its tests never run:

   % check: skip fragment of an MSBuild project file
   ```text
   <Compile Include="AnnotationPreferencesBarrelButtonTests.cs" />
   ```

   The other test projects pick up every `.cs` file themselves.

3. **Write the class.** `[TestClass]`, one `[TestMethod]` per behaviour, `[DataTestMethod]` with `[DataRow]` for a
   table of cases. Give the class a `/// <summary>` that says what it pins (the `commenting-code` rule); name each
   method after the behaviour, for example `ResetToDefaults_ChoosesTheWindowsBarrelButton`. Put a message on every
   assert that names the case, so a failure says which value broke. `AnnotationPreferencesBarrelButtonTests` is a
   short complete example.

4. **Restore every static you change.** Tests in one assembly share statics: `Viking.Common.SharedResources.HttpClient`,
   `Global.TextureCache`, static queues, `BarrelButtonBinding.Current`, `Properties.Settings.Default`. Save the value
   in `[TestInitialize]` and put it back in `[TestCleanup]`; call a queue's `ResetForTests()` in both:

   % check: skip fragment of a C# test class, from TileRevalidationQueueTests
   ```text
   [TestInitialize]
   public void Initialize()
   {
       _savedClient = Viking.Common.SharedResources.HttpClient;
       _folder = Path.Combine(Path.GetTempPath(), "TileRevalidation-" + Guid.NewGuid().ToString("N"));
       Directory.CreateDirectory(_folder);
       TileRevalidationQueue.ResetForTests();
   }

   [TestCleanup]
   public void Cleanup()
   {
       Viking.Common.SharedResources.HttpClient = _savedClient!;
       TileRevalidationQueue.ResetForTests();
       Drain();
       try { Directory.Delete(_folder, recursive: true); }
       catch (IOException) { }
   }
   ```

   For a user setting, save it before and restore it in `finally` (`ReviewChangeFeedTests`). A test that calls
   `Settings.Default.Save()` writes the test host's `user.config`, not your own Viking's, but the value stays there for
   the next run unless you restore it.

5. **Use one temp folder per test**: `Path.GetTempPath()` plus a GUID, made in `[TestInitialize]`, deleted in
   `[TestCleanup]` with `IOException` ignored. Never write into the checkout or the Viking cache.

6. **Wait for background writes before you assert or clean up.** Code that saves with `Task.Run` or fire-and-forget
   is still writing when the call returns. Poll for the file with a deadline, as
   `TilesToSectionMappingLoadTests.WaitForCache` does (15 s, then `Assert.IsTrue(..., "The transform cache was not saved.")`).
   Otherwise the cleanup races the write and the test fails now and then.

7. **Fake the network.** Pass `new HttpClient(handler)` with an `HttpMessageHandler` subclass that answers and
   records the requests (`ConditionalGetTests.StatusHandler`). Use `LoopbackHttpServer` (a 127.0.0.1 server in
   `VikingCoreTests`) only when the test is about the socket or HTTP stack (`OCPVolumesTests`).

8. **Run WPF code on an STA thread.** Start a `Thread`, `SetApartmentState(ApartmentState.STA)`, join it with a
   timeout and rethrow its failure, as `SliderWithValueBoxKeyboardTests` does. View models need no thread: test them
   directly.

9. **Decide between inconclusive and fail.** Call `Assert.Inconclusive("<what is missing>")` only when the machine
   lacks something the test can't make for itself; fail for everything else.

   | Situation | Use | Example |
   |---|---|---|
   | No checkout above the test binaries | `Assert.Inconclusive` | `ChangelogTests`: `VikingChangelog.md is not above the test folder.` |
   | 32-bit test host, no graphics device, unprimed local data | `Assert.Inconclusive` | `WinMsgInputWordTests` |
   | The code returns the wrong value | fail | every ordinary assert |
   | A search found nothing to check | fail | `Setting not compared: <name>` in `AnnotationPreferencesResetToDefaultsTests` |
   | The fixture no longer reaches the case the test is about | fail | `PolygonHoleFillTests`: `Catmull–Rom smoothing no longer expands the hole on this fixture; ...` (`Net4.8`) |

10. **Tag tests that need a live service** with `[TestCategory("IntegrationTest")]`. Only `AnnotationVizLibTests` and
    `WebAnnotationModelTest` skip that category by default, through this line in the project file; add it to any
    other project that gets such a test:

    % check: skip fragment of an MSBuild project file
    ```text
    <VSTestTestCaseFilter Condition="'$(VSTestTestCaseFilter)' == ''">TestCategory!=IntegrationTest</VSTestTestCaseFilter>
    ```

    A test that waits out a long timeout gets `[TestCategory("Slow")]`.

11. **Run it alone, then with its project, on every framework** the project builds:

    % check: skip needs a Viking Net4.8 checkout and Windows
    ```powershell
    dotnet test Clients/Viking/WebAnnotationTests/WebAnnotationTests.csproj --filter "FullyQualifiedName~AnnotationPreferencesBarrelButtonTests"
    dotnet test Clients/Viking/WebAnnotationTests/WebAnnotationTests.csproj
    ```

    Then run the integration tests you touched by hand:
    `dotnet test <project> --filter TestCategory=IntegrationTest`.

## Troubleshooting

| Symptom | Cause | Fix |
|---|---|---|
| `No test matches the given testcase filter ...` for a new `WebAnnotationTests` class | The file has no `<Compile Include>` line. | Add it (step 2). |
| Passes alone, fails in the full run (or the reverse) | A test changed a shared static and did not restore it. | Save and restore it (step 4); look for the last test that set it. |
| Fails now and then in cleanup with `IOException`, or a file is missing | A background save is still running. | Wait for the file before asserting or deleting (step 6). |
| Inconclusive on your machine | The test ran from copied binaries, a 32-bit host or without the data it names. | Run from a checkout; read the message. |
| A test calls a real server | No fake handler was passed, or it needs a live service. | Fake it (step 7) or tag it `IntegrationTest` (step 10). |

## Related pages

- [Viking client test projects on each branch](../reference/viking-client-test-projects-on-each-branch.md).
- [Viking repository checks in the client tests](../reference/viking-repository-checks-in-the-client-tests.md).
- [Add a Viking user setting or preference end to end](https://github.com/jamesra/Viking/blob/Net4.8/guides/how-to/add-a-viking-user-setting-or-preference.md).
- [Build and test the tools from source](build-and-test-from-source.md#viking-client-net48).
