using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NetArchTest.Rules;

namespace VikingArchitectureTests
{
    /// <summary>
    /// Dependency rules for the client: one test per rule, each holding on the code as it is. A rule never gets a
    /// silent exemption; a violation is fixed, or decided in a decision record that the exemption then cites.
    /// </summary>
    [TestClass]
    public class LayerRules
    {
        /// <summary>The viewer application; nothing but tests may build on it.</summary>
        private const string VikingExe = "Clients/Viking/Viking/Viking.csproj";

        /// <summary>The two viewer extensions: only Viking.exe (and tests) reference them, and neither uses the other.</summary>
        private static readonly string[] Extensions =
        {
            "Clients/Viking/WebAnnotation/WebAnnotation.csproj",
            "Clients/Viking/MeasurementExtension/Measurement.csproj",
        };

        /// <summary>The bottom layers: geometry, transforms and the volume model.</summary>
        private static readonly string[] CoreLibraries =
        {
            "Geometry.Core/Geometry.Core.csproj",
            "Geometry/Geometry.csproj",
            "Clients/VolumeModel/VolumeModel.csproj",
        };

        /// <summary>
        /// Namespaces of UI frameworks, MonoGame/XNA and Viking's viewer, annotation and graphics assemblies. The core
        /// libraries' own <c>Viking.VolumeModel</c> and <c>Viking.Common</c> (Common, below them) are not listed.
        /// </summary>
        private static readonly string[] UiAndViewerNamespaces =
        {
            "System.Windows", "Microsoft.Xna", "MonoGame",
            "Viking.UI", "Viking.ViewModels", "WebAnnotation", "VikingXNA",
        };

        private static ProjectGraph Graph => ProjectGraph.Current;

        /// <summary>Reason: a reference cycle has no build order and makes the projects in it one layer.</summary>
        [TestMethod]
        public void ProjectReferences_have_no_cycles()
        {
            IReadOnlyList<string> cycles = Graph.FindCycles();
            Assert.AreEqual(0, cycles.Count, "Project reference cycles:\n" + string.Join("\n", cycles));
        }

        /// <summary>Reason: Viking.exe is the top layer; a library that needs it belongs in it or below an interface.</summary>
        [TestMethod]
        public void No_library_references_Viking_exe()
        {
            ProjectNode viking = Graph.Get(VikingExe);
            Assert.IsTrue(viking.IsApplication, VikingExe + " should build an executable");

            List<string> violations = Graph.Nodes.Values
                .Where(n => !n.IsTest && n.References.Contains(viking.Path, StringComparer.OrdinalIgnoreCase))
                .Select(n => Graph.Relative(n))
                .OrderBy(s => s, StringComparer.Ordinal)
                .ToList();

            Assert.AreEqual(0, violations.Count, "Projects referencing Viking.exe:\n" + string.Join("\n", violations));
        }

        /// <summary>
        /// Reason: WebAnnotation and Measurement are plug-ins that Viking.exe loads; a library that needs one belongs
        /// in it or below an interface, and the two extensions must stay independent of each other.
        /// </summary>
        [TestMethod]
        public void Only_Viking_exe_and_tests_reference_the_extensions_and_they_do_not_reference_each_other()
        {
            ProjectNode[] extensions = Extensions.Select(Graph.Get).ToArray();
            List<string> violations = new List<string>();
            foreach (ProjectNode n in Graph.Nodes.Values.Where(n => !n.IsTest && n.Path != Graph.Get(VikingExe).Path))
                violations.AddRange(extensions.Where(e => n.References.Contains(e.Path, StringComparer.OrdinalIgnoreCase))
                    .Select(e => Graph.Relative(n) + " -> " + Graph.Relative(e)));
            foreach (ProjectNode e in extensions)
                violations.AddRange(Graph.ReachableFrom(e).Where(r => extensions.Contains(r))
                    .Select(r => Graph.Relative(e) + " reaches " + Graph.Relative(r)));

            Assert.AreEqual(0, violations.Count, string.Join("\n", violations.OrderBy(s => s, StringComparer.Ordinal)));
        }

        /// <summary>Reason: shipped code must not carry test code or test framework assemblies.</summary>
        [TestMethod]
        public void No_library_references_a_test_project()
        {
            List<string> violations = Graph.Nodes.Values
                .Where(n => !n.IsTest)
                .SelectMany(n => n.References.Select(r => Graph.Nodes[r]).Where(r => r.IsTest)
                    .Select(r => Graph.Relative(n) + " -> " + Graph.Relative(r)))
                .OrderBy(s => s, StringComparer.Ordinal)
                .ToList();

            Assert.AreEqual(0, violations.Count, "Libraries referencing test projects:\n" + string.Join("\n", violations));
        }

        /// <summary>
        /// Reason: geometry and the volume model are shared by the viewer, tools and servers, so they must build
        /// and run without a UI, MonoGame or any Viking viewer project.
        /// </summary>
        [TestMethod]
        public void Core_libraries_reach_no_UI_MonoGame_or_Viking_project()
        {
            List<string> violations = new List<string>();
            foreach (string core in CoreLibraries)
            {
                ProjectNode node = Graph.Get(core);
                foreach (ProjectNode reached in Graph.ReachableFrom(node).Append(node))
                {
                    bool viking = reached.Name.StartsWith("Viking", StringComparison.OrdinalIgnoreCase)
                        || reached.Name.StartsWith("WebAnnotation", StringComparison.OrdinalIgnoreCase)
                        || reached.Name.StartsWith("Monographics", StringComparison.OrdinalIgnoreCase);
                    if (reached.IsUi || reached.IsApplication || reached.IsTest || viking)
                        violations.Add(core + " reaches " + Graph.Relative(reached));
                }
            }

            Assert.AreEqual(0, violations.Count, string.Join("\n", violations));
        }

        /// <summary>
        /// Reason: the same layering at type level, so a direct assembly reference or a stray <c>using</c> that the
        /// project graph does not show is still caught.
        /// </summary>
        [TestMethod]
        public void Core_library_types_use_no_UI_MonoGame_or_Viking_viewer_namespace()
        {
            Assembly[] assemblies =
            {
                typeof(Geometry.CollectionExtensions).Assembly,       // Geometry.Core
                typeof(Geometry.Transforms.GridTransform).Assembly,   // Geometry
                typeof(Viking.VolumeModel.Volume).Assembly,           // VolumeModel
            };

            List<string> violations = new List<string>();
            foreach (Assembly assembly in assemblies)
            {
                NetArchTest.Rules.TestResult result =Types.InAssembly(assembly).ShouldNot().HaveDependencyOnAny(UiAndViewerNamespaces).GetResult();
                if (!result.IsSuccessful)
                    violations.AddRange(result.FailingTypeNames.Select(t => assembly.GetName().Name + ": " + t));
            }

            Assert.AreEqual(0, violations.Count, "Core types depending on UI or viewer namespaces:\n" + string.Join("\n", violations));
        }
    }
}
