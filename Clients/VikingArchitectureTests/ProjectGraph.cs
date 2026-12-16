using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace VikingArchitectureTests
{
    /// <summary>
    /// One project in the client reference graph, read from its .csproj.
    /// </summary>
    internal sealed class ProjectNode
    {
        public ProjectNode(string path, string name, IReadOnlyList<string> references, bool isTest, bool isApplication, bool isUi)
        {
            Path = path;
            Name = name;
            References = references;
            IsTest = isTest;
            IsApplication = isApplication;
            IsUi = isUi;
        }

        /// <summary>Full path of the .csproj file.</summary>
        public string Path { get; }

        /// <summary>File name of the .csproj without extension.</summary>
        public string Name { get; }

        /// <summary>Full paths of the projects this one names in a <c>ProjectReference</c>.</summary>
        public IReadOnlyList<string> References { get; }

        /// <summary>A test project: a test SDK or framework reference, or a name ending in Test or Tests.</summary>
        public bool IsTest { get; }

        /// <summary>Builds an executable (<c>OutputType</c> Exe or WinExe).</summary>
        public bool IsApplication { get; }

        /// <summary>Uses WinForms, WPF or MonoGame/XNA.</summary>
        public bool IsUi { get; }

        public override string ToString() => Name;
    }

    /// <summary>
    /// The <c>ProjectReference</c> graph of <c>Clients/Viking.sln</c> and every project it reaches, read from the
    /// .csproj files in the checkout (the same graph the improvement loop's extractor builds).
    /// </summary>
    internal sealed class ProjectGraph
    {
        private static readonly Regex SolutionProject = new Regex(
            "^Project\\(\"\\{[^}]+\\}\"\\) = \"[^\"]*\", \"([^\"]+\\.csproj)\"", RegexOptions.Multiline);

        private static readonly string[] UiAssemblyReferences =
            { "System.Windows.Forms", "PresentationCore", "PresentationFramework", "WindowsBase", "Microsoft.Xna" };

        private static readonly string[] TestPackages =
            { "Microsoft.NET.Test.Sdk", "MSTest.TestFramework", "xunit", "NUnit", "Microsoft.VisualStudio.QualityTools.UnitTestFramework" };

        private ProjectGraph(string repoRoot, IReadOnlyDictionary<string, ProjectNode> nodes)
        {
            RepoRoot = repoRoot;
            Nodes = nodes;
        }

        /// <summary>The checkout root (the folder holding <c>Clients/Viking.sln</c>).</summary>
        public string RepoRoot { get; }

        /// <summary>Projects keyed by full .csproj path, case-insensitive.</summary>
        public IReadOnlyDictionary<string, ProjectNode> Nodes { get; }

        private static ProjectGraph? _current;

        /// <summary>The graph of the checkout this test assembly was built from.</summary>
        public static ProjectGraph Current => _current ??= Load(FindRepoRoot(AppDomain.CurrentDomain.BaseDirectory));

        /// <summary>Walks up from <paramref name="start"/> to the folder that holds <c>Clients/Viking.sln</c>.</summary>
        public static string FindRepoRoot(string start)
        {
            for (DirectoryInfo? dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(System.IO.Path.Combine(dir.FullName, "Clients", "Viking.sln")))
                    return dir.FullName;
            }

            throw new DirectoryNotFoundException("No Clients/Viking.sln above " + start);
        }

        /// <summary>Reads Viking.sln under <paramref name="repoRoot"/> and follows every <c>ProjectReference</c>.</summary>
        public static ProjectGraph Load(string repoRoot)
        {
            string sln = System.IO.Path.Combine(repoRoot, "Clients", "Viking.sln");
            string slnDir = System.IO.Path.GetDirectoryName(sln)!;
            Stack<string> pending = new Stack<string>(
                SolutionProject.Matches(File.ReadAllText(sln)).Cast<Match>()
                    .Select(m => Normalize(System.IO.Path.Combine(slnDir, m.Groups[1].Value))));

            Dictionary<string, ProjectNode> nodes = new Dictionary<string, ProjectNode>(StringComparer.OrdinalIgnoreCase);
            while (pending.Count > 0)
            {
                string path = pending.Pop();
                if (nodes.ContainsKey(path))
                    continue;

                ProjectNode node = Read(path);
                nodes.Add(path, node);
                foreach (string reference in node.References)
                    pending.Push(reference);
            }

            return new ProjectGraph(repoRoot, nodes);
        }

        private static ProjectNode Read(string path)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException("Project named in Viking.sln or a ProjectReference is missing", path);

            XDocument doc = XDocument.Load(path);
            string dir = System.IO.Path.GetDirectoryName(path)!;
            string name = System.IO.Path.GetFileNameWithoutExtension(path);

            IEnumerable<XElement> Elements(string localName) =>
                doc.Descendants().Where(e => e.Name.LocalName == localName);

            IEnumerable<string> Includes(string localName) =>
                Elements(localName).Select(e => (string?)e.Attribute("Include")).Where(s => s != null).Select(s => s!);

            List<string> references = Includes("ProjectReference")
                .Select(r => Normalize(System.IO.Path.Combine(dir, r)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            // Old-style References carry version suffixes ("System.Windows.Forms, Version=..."); compare the name only.
            List<string> assemblyReferences = Includes("Reference").Select(r => r.Split(',')[0].Trim()).ToList();
            List<string> packages = Includes("PackageReference").ToList();

            bool isTest = name.EndsWith("Test", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("Tests", StringComparison.OrdinalIgnoreCase)
                || packages.Concat(assemblyReferences).Any(p => TestPackages.Any(t => p.StartsWith(t, StringComparison.OrdinalIgnoreCase)));

            bool isApplication = Elements("OutputType")
                .Any(e => e.Value.Trim().Equals("Exe", StringComparison.OrdinalIgnoreCase)
                       || e.Value.Trim().Equals("WinExe", StringComparison.OrdinalIgnoreCase));

            bool isUi = Elements("UseWPF").Concat(Elements("UseWindowsForms"))
                    .Any(e => e.Value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase))
                || packages.Any(p => p.StartsWith("MonoGame", StringComparison.OrdinalIgnoreCase))
                || assemblyReferences.Any(r => UiAssemblyReferences.Any(u => r.StartsWith(u, StringComparison.OrdinalIgnoreCase)));

            return new ProjectNode(path, name, references, isTest, isApplication, isUi);
        }

        private static string Normalize(string path) => System.IO.Path.GetFullPath(path.Replace('\\', System.IO.Path.DirectorySeparatorChar));

        /// <summary>The project at <paramref name="repoRelativePath"/> (forward or back slashes).</summary>
        public ProjectNode Get(string repoRelativePath)
        {
            string path = Normalize(System.IO.Path.Combine(RepoRoot, repoRelativePath));
            if (!Nodes.TryGetValue(path, out ProjectNode? node))
                throw new KeyNotFoundException(repoRelativePath + " is not in the Viking.sln reference graph");
            return node;
        }

        /// <summary>Every project <paramref name="start"/> reaches through <c>ProjectReference</c>s, not itself.</summary>
        public IReadOnlyCollection<ProjectNode> ReachableFrom(ProjectNode start)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Stack<string> pending = new Stack<string>(start.References);
            while (pending.Count > 0)
            {
                string path = pending.Pop();
                if (!seen.Add(path))
                    continue;
                foreach (string reference in Nodes[path].References)
                    pending.Push(reference);
            }

            return seen.Select(p => Nodes[p]).ToList();
        }

        /// <summary>
        /// Each cycle found by depth-first search, as the project names along it (first name repeated at the end).
        /// </summary>
        public IReadOnlyList<string> FindCycles()
        {
            List<string> cycles = new List<string>();
            Dictionary<string, int> state = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); // 1 open, 2 done
            List<string> stack = new List<string>();

            void Visit(string path)
            {
                state[path] = 1;
                stack.Add(path);
                foreach (string reference in Nodes[path].References)
                {
                    state.TryGetValue(reference, out int s);
                    if (s == 1)
                    {
                        int from = stack.FindIndex(p => string.Equals(p, reference, StringComparison.OrdinalIgnoreCase));
                        cycles.Add(string.Join(" -> ", stack.Skip(from).Append(reference).Select(p => Nodes[p].Name)));
                    }
                    else if (s == 0)
                    {
                        Visit(reference);
                    }
                }

                stack.RemoveAt(stack.Count - 1);
                state[path] = 2;
            }

            foreach (string path in Nodes.Keys.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                if (!state.ContainsKey(path))
                    Visit(path);
            }

            return cycles;
        }

        /// <summary>The project's path relative to the checkout, for messages.</summary>
        public string Relative(ProjectNode node) =>
            node.Path.StartsWith(RepoRoot, StringComparison.OrdinalIgnoreCase)
                ? node.Path.Substring(RepoRoot.Length).TrimStart('\\', '/')
                : node.Path;
    }
}
