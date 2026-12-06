using System.Xml.Linq;

namespace Viking.ArchitectureTests;

/// <summary>
/// One project of the repo, read from its .csproj file, with the facts the dependency rules classify it by.
/// </summary>
/// <param name="Path">Repo-relative path with forward slashes, e.g. <c>Servers/DataExport/DataExport.csproj</c>.</param>
/// <param name="Document">The parsed .csproj.</param>
public sealed record ProjectNode(string Path, XDocument Document)
{
    /// <summary>
    /// Package or assembly names whose reference marks a test project: the test SDK, and each framework's
    /// metapackage, framework package and runner adapter. Packages that only extend a framework
    /// (<c>xunit.extensibility.core</c>, <c>xunit.assert</c>) are left out: a library may build on them.
    /// </summary>
    private static readonly string[] TestFrameworks =
    [
        "Microsoft.NET.Test.Sdk",
        "MSTest", "MSTest.TestFramework", "MSTest.TestAdapter",
        "xunit", "xunit.core", "xunit.v3", "xunit.runner.visualstudio",
        "NUnit", "NUnit3TestAdapter",
        "TUnit",
        "Microsoft.VisualStudio.QualityTools.UnitTestFramework",
    ];

    /// <summary>
    /// A test project declares itself one (<c>IsTestProject</c>, the old <c>TestProjectType</c>), is built with the
    /// MSTest project SDK, or references a test framework. Names are not used: <c>MonogameTestbed</c> is an
    /// application, <c>SmtpTest</c> a console tool.
    /// </summary>
    public bool IsTest =>
        Property("IsTestProject").Any(v => v.Equals("true", StringComparison.OrdinalIgnoreCase)) ||
        Property("TestProjectType").Any() ||
        (Document.Root?.Attribute("Sdk")?.Value ?? "").StartsWith("MSTest.Sdk", StringComparison.OrdinalIgnoreCase) ||
        Items("PackageReference").Concat(Items("Reference"))
            .Select(i => i.Split(',')[0].Trim())
            .Any(name => TestFrameworks.Contains(name, StringComparer.OrdinalIgnoreCase));

    /// <summary>An executable: <c>OutputType</c> Exe or WinExe.</summary>
    public bool IsExecutable =>
        Property("OutputType").Any(v => v.Equals("Exe", StringComparison.OrdinalIgnoreCase) ||
                                        v.Equals("WinExe", StringComparison.OrdinalIgnoreCase));

    /// <summary>A web service host: built with the ASP.NET Core SDK.</summary>
    public bool IsWebHost =>
        (Document.Root?.Attribute("Sdk")?.Value ?? "").StartsWith("Microsoft.NET.Sdk.Web", StringComparison.OrdinalIgnoreCase);

    /// <summary>A library other projects may share: not a test, not an executable, not a service host.</summary>
    public bool IsLibrary => !IsTest && !IsExecutable && !IsWebHost;

    /// <summary>Values of every <c>&lt;name&gt;</c> property element, whatever its condition.</summary>
    public IEnumerable<string> Property(string name) =>
        Document.Descendants().Where(e => e.Name.LocalName == name).Select(e => e.Value.Trim());

    /// <summary>The <c>Include</c> attribute of every item of the given type.</summary>
    public IEnumerable<string> Items(string itemType) =>
        Document.Descendants().Where(e => e.Name.LocalName == itemType)
            .Select(e => e.Attribute("Include")?.Value).OfType<string>();
}

/// <summary>A <c>ProjectReference</c> from one .csproj to another.</summary>
/// <param name="From">Repo-relative path of the referencing .csproj (the file the reference is written in).</param>
/// <param name="To">Repo-relative path the reference resolves to; the file may not exist.</param>
/// <param name="Include">The <c>Include</c> value as written.</param>
public sealed record ProjectEdge(string From, string To, string Include)
{
    public override string ToString() => $"{From} -> {To} (Include=\"{Include}\")";
}

/// <summary>
/// The ProjectReference graph of every .csproj under the repo root. Submodules (<c>gRPC_Protos</c>,
/// <c>Servers/Libs/*</c>), <c>Servers/docs</c>, build output, ignored scratch folders (<c>/tmp_*</c>) and WPF
/// temporary projects (<c>*_wpftmp.csproj</c>) are left out.
/// </summary>
public sealed class ProjectGraph
{
    private static readonly string[] ExcludedDirectoryNames = ["bin", "obj", ".git", ".vs", "node_modules"];
    private static readonly string[] ExcludedPrefixes = ["gRPC_Protos/", "Servers/Libs/", "Servers/docs/"];

    public string Root { get; }
    public IReadOnlyDictionary<string, ProjectNode> Nodes { get; }
    public IReadOnlyList<ProjectEdge> Edges { get; }

    private ProjectGraph(string root, IReadOnlyDictionary<string, ProjectNode> nodes, IReadOnlyList<ProjectEdge> edges)
    {
        Root = root;
        Nodes = nodes;
        Edges = edges;
    }

    private static readonly Lazy<ProjectGraph> Current = new(() => Load(FindRepoRoot()));

    /// <summary>The graph of the checkout this test assembly was built from, read once per test run.</summary>
    public static ProjectGraph Repo => Current.Value;

    /// <summary>Walks up from the test assembly's folder to the folder that holds <c>gRPC.sln</c>.</summary>
    public static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(System.IO.Path.Combine(dir.FullName, "gRPC.sln")))
                return dir.FullName;
        }

        throw new InvalidOperationException($"No folder above {AppContext.BaseDirectory} holds gRPC.sln.");
    }

    /// <summary>Reads every .csproj under <paramref name="root"/> and its ProjectReference items.</summary>
    public static ProjectGraph Load(string root)
    {
        var nodes = new SortedDictionary<string, ProjectNode>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in EnumerateFiles(root, root, "*.csproj"))
            nodes[Relative(root, file)] = new ProjectNode(Relative(root, file), XDocument.Load(file));

        var edges = new List<ProjectEdge>();
        foreach (var node in nodes.Values)
        {
            string dir = System.IO.Path.GetDirectoryName(System.IO.Path.Combine(root, node.Path))!;
            foreach (string include in node.Items("ProjectReference"))
            {
                string target = System.IO.Path.GetFullPath(System.IO.Path.Combine(dir, include.Replace('\\', '/')));
                edges.Add(new ProjectEdge(node.Path, Relative(root, target), include));
            }
        }

        return new ProjectGraph(root, nodes, edges);
    }

    /// <summary>Repo-relative paths of the files matching <paramref name="pattern"/>, with the graph's exclusions.</summary>
    public IEnumerable<string> Files(string pattern) => EnumerateFiles(Root, Root, pattern).Select(f => Relative(Root, f));

    private static IEnumerable<string> EnumerateFiles(string root, string dir, string pattern)
    {
        foreach (string file in Directory.EnumerateFiles(dir, pattern))
        {
            if (!file.EndsWith("_wpftmp.csproj", StringComparison.OrdinalIgnoreCase))
                yield return file;
        }

        foreach (string sub in Directory.EnumerateDirectories(dir))
        {
            string name = System.IO.Path.GetFileName(sub);
            string rel = Relative(root, sub) + "/";
            bool excluded = ExcludedDirectoryNames.Contains(name, StringComparer.OrdinalIgnoreCase) ||
                            (dir == root && name.StartsWith("tmp_", StringComparison.OrdinalIgnoreCase)) ||
                            ExcludedPrefixes.Any(p => rel.StartsWith(p, StringComparison.OrdinalIgnoreCase));
            if (excluded)
                continue;
            foreach (string file in EnumerateFiles(root, sub, pattern))
                yield return file;
        }
    }

    private static string Relative(string root, string path) =>
        System.IO.Path.GetRelativePath(root, path).Replace('\\', '/');

    /// <summary>The project an edge points at, or null when the file is missing or outside the graph.</summary>
    public ProjectNode? Target(ProjectEdge edge) => Nodes.GetValueOrDefault(edge.To);

    /// <summary>
    /// True when <paramref name="path"/> lies in a folder the graph leaves out as external code (the submodules and
    /// vendored libraries <c>gRPC_Protos</c> and <c>Servers/Libs/*</c>, and <c>Servers/docs</c>).
    /// </summary>
    public static bool IsExternal(string path) =>
        ExcludedPrefixes.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Strongly connected components with more than one project, plus projects that reference themselves
    /// (Tarjan's algorithm). Each cycle is sorted by path.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<string>> Cycles()
    {
        var adjacency = Nodes.Keys.ToDictionary(k => k, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);
        foreach (var edge in Edges.Where(e => Nodes.ContainsKey(e.To)))
            adjacency[edge.From].Add(Nodes[edge.To].Path);

        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var low = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var stack = new Stack<string>();
        var onStack = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cycles = new List<IReadOnlyList<string>>();

        void Visit(string v)
        {
            index[v] = low[v] = index.Count;
            stack.Push(v);
            onStack.Add(v);
            foreach (string w in adjacency[v])
            {
                if (!index.ContainsKey(w))
                {
                    Visit(w);
                    low[v] = Math.Min(low[v], low[w]);
                }
                else if (onStack.Contains(w))
                {
                    low[v] = Math.Min(low[v], index[w]);
                }
            }

            if (low[v] != index[v])
                return;
            var component = new List<string>();
            string popped;
            do
            {
                popped = stack.Pop();
                onStack.Remove(popped);
                component.Add(popped);
            } while (!string.Equals(popped, v, StringComparison.OrdinalIgnoreCase));

            if (component.Count > 1 || adjacency[v].Contains(v, StringComparer.OrdinalIgnoreCase))
                cycles.Add(component.Order(StringComparer.OrdinalIgnoreCase).ToList());
        }

        foreach (string node in adjacency.Keys)
        {
            if (!index.ContainsKey(node))
                Visit(node);
        }

        return cycles;
    }
}
