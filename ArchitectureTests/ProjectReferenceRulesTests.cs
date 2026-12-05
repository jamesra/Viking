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
    public void Projects_HaveNoReferenceCycles()
    {
        // Reason: a cycle makes the projects one unit that cannot be built, tested or layered apart.
        var cycles = Graph.Cycles().Select(c => string.Join(" <-> ", c));
        AssertNone(cycles, "Projects reference each other in a cycle");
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
