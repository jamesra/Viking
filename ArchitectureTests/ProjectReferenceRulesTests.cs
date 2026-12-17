namespace Viking.ArchitectureTests;

/// <summary>
/// Dependency rules over the repo's ProjectReference graph. Each rule held on the graph when it was added; a rule
/// that fails is fixed in the code or changed through a decision record, never silenced with an exemption.
/// </summary>
[TestClass]
public sealed class ProjectReferenceRulesTests
{
    /// <summary>Folders whose projects make up the client applications (the Viking client, Jotunn, Bifrost viewers).</summary>
    private static readonly string[] ClientApplicationFolders = ["Clients/Viking/", "Clients/Jotunn/", "Clients/Bifrost/"];

    private static ProjectGraph Graph => ProjectGraph.Repo;

    private static bool IsUnder(string path, string folder) => path.StartsWith(folder, StringComparison.OrdinalIgnoreCase);

    private static void AssertNone(IEnumerable<object> violations, string rule)
    {
        var list = violations.Select(v => v.ToString()).ToList();
        Assert.AreEqual(0, list.Count, $"{rule}. Violations:{Environment.NewLine}{string.Join(Environment.NewLine, list)}");
    }

    [TestMethod]
    public void Graph_IsReadFromTheRepo()
    {
        // Guards every other rule: an empty or wrongly rooted graph would pass them all.
        Assert.IsTrue(Graph.Nodes.ContainsKey("Servers/GrpcAnnotationService/GrpcAnnotationService.csproj"),
            $"Graph rooted at {Graph.Root} lacks the gRPC annotation service.");
        Assert.IsTrue(Graph.Nodes.Count > 100, $"Only {Graph.Nodes.Count} projects found under {Graph.Root}.");
        Assert.IsTrue(Graph.Edges.Count > 300, $"Only {Graph.Edges.Count} references found under {Graph.Root}.");
    }

    [TestMethod]
    public void Projects_AreClassifiedByKind()
    {
        // Guards the library rule: a project kind that is no longer recognised would turn its half of the rule off.
        (string Path, bool IsTest, bool IsExecutable, bool IsWebHost)[] known =
        [
            ("Geometry/Geometry.csproj", false, false, false),
            ("GeometryTests/GeometryTests.csproj", true, false, false),
            // A library on purpose (decision 0007): a test framework reference would turn it into a test project.
            ("GeometryTestSupport/GeometryTestSupport.csproj", false, false, false),
            ("Clients/MonogameTestbed/MonogameTestbed.csproj", false, true, false),
            ("Clients/Hamr/Hamr/Hamr.csproj", false, true, false),
            ("Clients/Hamr/Hamr.Core/Hamr.Core.csproj", false, false, false),
            ("Clients/Viking/Viking/Viking.csproj", false, true, false),
            ("Servers/GrpcAnnotationService/GrpcAnnotationService.csproj", false, false, true),
        ];
        foreach (var expected in known)
        {
            var node = Graph.Nodes[expected.Path];
            Assert.AreEqual((expected.IsTest, expected.IsExecutable, expected.IsWebHost),
                (node.IsTest, node.IsExecutable, node.IsWebHost), $"Kind (test, executable, web host) of {expected.Path}");
            Assert.AreEqual(!(expected.IsTest || expected.IsExecutable || expected.IsWebHost), node.IsLibrary,
                $"IsLibrary of {expected.Path}");
        }
    }

    [TestMethod]
    public void Servers_NeverReferenceClientApplications()
    {
        // Reason: servers deploy without the desktop clients; a server that needs client code needs a shared library.
        var violations = Graph.Edges.Where(e => IsUnder(e.From, "Servers/") && IsUnder(e.To, "Clients/") &&
                                                (ClientApplicationFolders.Any(f => IsUnder(e.To, f)) ||
                                                 Graph.Target(e)?.IsExecutable == true));
        AssertNone(violations, "A project under Servers/ references a client application");
    }

    [TestMethod]
    public void GrpcClient_NeverReferencesServerProjects()
    {
        // Reason: the gRPC client talks to the servers only through the generated gRPC_Protos contracts.
        var violations = Graph.Edges.Where(e => IsUnder(e.From, "Clients/WebAnnotationModel.gRPC/") &&
                                                IsUnder(e.To, "Servers/"));
        AssertNone(violations, "The gRPC client (Clients/WebAnnotationModel.gRPC) references a server project");
    }

    [TestMethod]
    public void Libraries_NeverReferenceApplicationsHostsOrTests()
    {
        // Reason: shared libraries sit below applications, service hosts and tests; an upward reference drags them in.
        var violations = Graph.Edges.Where(e => Graph.Nodes[e.From].IsLibrary &&
                                                Graph.Target(e) is { IsLibrary: false });
        AssertNone(violations, "A library references an application, a service host or a test project");
    }

    [TestMethod]
    public void ProductionProjects_NeverReferenceTestProjects()
    {
        // Reason: an application or service host that references a test project ships test code and its test
        // framework; helpers both need belong in a library (GeometryTestSupport for the FsCheck geometry generators).
        // Decision record: Documentation/source/decisions/0007-production-projects-never-reference-test-projects.md.
        var violations = Graph.Edges.Where(e => !Graph.Nodes[e.From].IsTest && Graph.Target(e) is { IsTest: true });
        AssertNone(violations, "A project that is not a test references a test project");
    }

    /// <summary>The foundation libraries: the geometry, utility, annotation-contract and visualization libraries.</summary>
    private static readonly string[] FoundationLibraries =
    [
        "Geometry.Core/Geometry.Core.csproj",
        "Geometry/Geometry.csproj",
        "Utils/Utils.csproj",
        "GeometrySqlTypeMapper/GeometryOGCMapper.csproj",
        "AnnotationInterfaces/AnnotationInterfaces.csproj",
        "AnnotationVizLib/AnnotationVizLib.csproj",
        "AnnotationVizLibODataClient/AnnotationVizLibODataClient.csproj",
    ];

    [TestMethod]
    public void Foundation_LibrariesNeverDependOnClientsOrServers()
    {
        // Reason: the foundation libraries are shared by clients and servers; a transitive dependency on either
        // drags a client or a service into every consumer, even where each direct reference looks harmless.
        AssertNone(FoundationDependencyViolations(Graph, FoundationLibraries),
            "A foundation library depends, directly or transitively, on a project under Clients/ or Servers/");
    }

    [TestMethod]
    public void FoundationDependencyViolations_FlagTransitiveReachAndMissingLibraries()
    {
        // Guards Foundation_LibrariesNeverDependOnClientsOrServers: the repo has no violation to show the rule bites.
        string root = Directory.CreateTempSubdirectory("arch-foundation-").FullName;
        try
        {
            WriteProject(root, "Found/Found.csproj", "../Mid/Mid.csproj");
            WriteProject(root, "Mid/Mid.csproj", "../Clients/App/App.csproj");
            WriteProject(root, "Clients/App/App.csproj");
            WriteProject(root, "Clean/Clean.csproj", "../Mid2/Mid2.csproj");
            WriteProject(root, "Mid2/Mid2.csproj");
            var graph = ProjectGraph.Load(root);

            var reached = FoundationDependencyViolations(graph, ["Found/Found.csproj", "Clean/Clean.csproj"]).ToList();
            Assert.AreEqual(1, reached.Count, string.Join("; ", reached));
            StringAssert.Contains(reached[0], "Found/Found.csproj");
            StringAssert.Contains(reached[0], "Clients/App/App.csproj");

            var missing = FoundationDependencyViolations(graph, ["Clean/Clean.csproj", "Gone/Gone.csproj"]).ToList();
            Assert.AreEqual(1, missing.Count, string.Join("; ", missing));
            StringAssert.Contains(missing[0], "Gone/Gone.csproj");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// For each named project: a violation when it is not in the graph (so the rule cannot pass vacuously), and one per
    /// project under <c>Clients/</c> or <c>Servers/</c> in its transitive ProjectReference closure.
    /// </summary>
    private static IEnumerable<string> FoundationDependencyViolations(ProjectGraph graph, IEnumerable<string> libraries)
    {
        foreach (string library in libraries)
        {
            if (!graph.Nodes.ContainsKey(library))
            {
                yield return $"{library} is not in the project graph";
                continue;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { library };
            var pending = new Stack<string>([library]);
            while (pending.Count > 0)
            {
                string current = pending.Pop();
                foreach (var edge in graph.Edges.Where(e => string.Equals(e.From, current, StringComparison.OrdinalIgnoreCase)))
                {
                    if (!seen.Add(edge.To))
                        continue;
                    if (IsUnder(edge.To, "Clients/") || IsUnder(edge.To, "Servers/"))
                        yield return $"{library} reaches {edge.To} (via {edge.From})";
                    pending.Push(edge.To);
                }
            }
        }
    }

    [TestMethod]
    [DataRow("Microsoft.NET.Sdk", "Microsoft.NET.Test.Sdk", true)]
    [DataRow("Microsoft.NET.Sdk", "MSTest.TestFramework", true)]
    [DataRow("Microsoft.NET.Sdk", "MSTest.TestAdapter", true)]
    // The metapackage and the project SDK that current MSTest templates use.
    [DataRow("Microsoft.NET.Sdk", "MSTest", true)]
    [DataRow("MSTest.Sdk/3.9.3", "FsCheck", true)]
    [DataRow("Microsoft.NET.Sdk", "xunit", true)]
    [DataRow("Microsoft.NET.Sdk", "xunit.core", true)]
    [DataRow("Microsoft.NET.Sdk", "xunit.v3", true)]
    [DataRow("Microsoft.NET.Sdk", "xunit.runner.visualstudio", true)]
    [DataRow("Microsoft.NET.Sdk", "NUnit", true)]
    [DataRow("Microsoft.NET.Sdk", "nunit3testadapter", true)]
    [DataRow("Microsoft.NET.Sdk", "TUnit", true)]
    // Not test frameworks: a generator library, a package that extends xunit, a name that only starts like one.
    [DataRow("Microsoft.NET.Sdk", "FsCheck", false)]
    [DataRow("Microsoft.NET.Sdk", "xunit.extensibility.core", false)]
    [DataRow("Microsoft.NET.Sdk", "MSTestHelpers", false)]
    public void IsTest_RecognisesEveryTestFrameworkPackage(string sdk, string package, bool expected)
    {
        // Guards ProductionProjects_NeverReferenceTestProjects and the library rule: a test project built on a
        // package the classifier does not know counts as a library, and any project may then reference it.
        var node = new ProjectNode("P/P.csproj", System.Xml.Linq.XDocument.Parse(
            $"<Project Sdk=\"{sdk}\"><ItemGroup><PackageReference Include=\"{package}\" Version=\"1.0.0\" /></ItemGroup></Project>"));

        Assert.AreEqual(expected, node.IsTest, $"Sdk {sdk}, package {package}");
    }

    [TestMethod]
    public void Projects_HaveNoReferenceCycles()
    {
        // Reason: a cycle makes the projects one unit that cannot be built, tested or layered apart.
        var cycles = Graph.Cycles().Select(c => string.Join(" <-> ", c));
        AssertNone(cycles, "Projects reference each other in a cycle");
    }

    [TestMethod]
    public void ProjectReferences_AllResolve()
    {
        // Reason: a reference to a missing project breaks the build of its project and hides the edge from every
        // other rule. External folders (submodules, vendored libraries) are outside the graph but must still exist.
        // Decision record: Documentation/source/decisions/0006-every-project-reference-resolves.md.
        AssertNone(UnresolvedReferences(Graph), "A ProjectReference points at a project that does not exist");
    }

    [TestMethod]
    public void UnresolvedReferences_FlagsMissingProjectsAndMissingExternalFiles()
    {
        // Guards ProjectReferences_AllResolve: the repo has no dead reference left to show the rule still bites.
        string root = Directory.CreateTempSubdirectory("arch-refs-").FullName;
        try
        {
            WriteProject(root, "App/App.csproj",
                "../Lib/Lib.csproj", "../Gone/Gone.csproj", "../Servers/Libs/Ext/Ext.csproj",
                "../Servers/Libs/Missing/Missing.csproj", "../Lib/obj/Stray.csproj");
            WriteProject(root, "Lib/Lib.csproj");
            WriteProject(root, "Servers/Libs/Ext/Ext.csproj");
            // Exists, but in a folder the graph skips without treating it as external.
            WriteProject(root, "Lib/obj/Stray.csproj");

            var unresolved = UnresolvedReferences(ProjectGraph.Load(root)).Select(e => e.To).Order().ToList();

            CollectionAssert.AreEqual(
                new[] { "Gone/Gone.csproj", "Lib/obj/Stray.csproj", "Servers/Libs/Missing/Missing.csproj" }, unresolved);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    [DataRow("gRPC_Protos/Viking.gRPC.csproj", true)]
    [DataRow("Servers/Libs/EntityFrameworkExtras/EntityFrameworkExtras.csproj", true)]
    [DataRow("Servers/docs/Docs.csproj", true)]
    // Windows resolves a reference whatever its case, so the allowance must too.
    [DataRow("servers/libs/EntityFrameworkExtras/EntityFrameworkExtras.csproj", true)]
    // Only the named folders: not their parents, not siblings that share the start of the name, not a path
    // that leaves the repo.
    [DataRow("Servers/DataExport/DataExport.csproj", false)]
    [DataRow("Clients/Common/Common.csproj", false)]
    [DataRow("Servers/LibsOther/Other.csproj", false)]
    [DataRow("gRPC_ProtosOther/Other.csproj", false)]
    [DataRow("../Servers/Libs/Other/Other.csproj", false)]
    public void IsExternal_OnlyTheExternalFolders(string path, bool expected)
    {
        // Guards ProjectReferences_AllResolve: a wider external list would let dead references through unseen.
        Assert.AreEqual(expected, ProjectGraph.IsExternal(path), path);
    }

    /// <summary>
    /// References whose target is neither a project in the graph nor an existing file in an external folder
    /// (<see cref="ProjectGraph.IsExternal"/>).
    /// </summary>
    private static IEnumerable<ProjectEdge> UnresolvedReferences(ProjectGraph graph) =>
        graph.Edges.Where(e => graph.Target(e) is null &&
                               !(ProjectGraph.IsExternal(e.To) && File.Exists(Path.Combine(graph.Root, e.To))));

    /// <summary>Writes a minimal SDK project at <paramref name="path"/> with the given ProjectReference includes.</summary>
    private static void WriteProject(string root, string path, params string[] references)
    {
        string full = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        string items = string.Concat(references.Select(r => $"<ProjectReference Include=\"{r}\" />"));
        File.WriteAllText(full, $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup>{items}</ItemGroup></Project>");
    }

    [TestMethod]
    public void GeneratedGrpcTypes_ComeOnlyFromGrpcProtos()
    {
        // Reason: one .proto compiled in two assemblies gives two incompatible copies of every message type.
        var protobufItems = Graph.Nodes.Values
            .SelectMany(n => n.Items("Protobuf").Select(include => (Project: n.Path, Proto: Resolve(n.Path, include))))
            .Distinct()
            .ToList();
        var outsideProtos = protobufItems.Where(i => !IsUnder(i.Proto, "gRPC_Protos/"))
            .Select(i => $"{i.Project} compiles {i.Proto}, outside gRPC_Protos");
        var compiledTwice = protobufItems.GroupBy(i => i.Proto, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key} is compiled by {string.Join(", ", g.Select(i => i.Project))}");
        var strayProtoFiles = Graph.Files("*.proto").Select(f => $"{f} is a .proto file outside gRPC_Protos");

        AssertNone(outsideProtos.Concat(compiledTwice).Concat(strayProtoFiles),
            "Generated gRPC types come from somewhere other than one project compiling gRPC_Protos");
    }

    /// <summary>Resolves an item path written in <paramref name="project"/> to a repo-relative path.</summary>
    private static string Resolve(string project, string include)
    {
        string dir = Path.GetDirectoryName(Path.Combine(Graph.Root, project))!;
        string full = Path.GetFullPath(Path.Combine(dir, include.Replace('\\', '/')));
        return Path.GetRelativePath(Graph.Root, full).Replace('\\', '/');
    }
}
