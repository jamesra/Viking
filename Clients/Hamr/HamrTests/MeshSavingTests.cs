using AnnotationVizLib;
using Geometry;
using Geometry.Meshing;
using Hamr.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MorphologyMesh;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using UnitsAndScale;
using Path = System.IO.Path;

namespace HamrTests
{
    /// <summary>What File, Save Mesh offers, names and writes, and what happens to an older file when it fails.</summary>
    [TestClass]
    public class MeshSavingTests
    {
        static readonly XNamespace Dae = "http://www.collada.org/2008/03/COLLADASchema";
        static readonly IScale Scale = new Scale(new AxisUnits(1, "nm"), new AxisUnits(1, "nm"), new AxisUnits(1, "nm"));

        string _folder;

        [TestInitialize]
        public void MakeFolder() => _folder = Directory.CreateTempSubdirectory("HamrSave").FullName;

        [TestCleanup]
        public void RemoveFolder() => Directory.Delete(_folder, recursive: true);

        string InFolder(string name) => Path.Combine(_folder, name);

        /// <summary>A structure of one triangle; <paramref name="finished"/> false leaves it as it is just before the last pass.</summary>
        static MeshedStructure Structure(MorphologyGraph graph, bool finished = true)
        {
            CompositeMeshModel model = new();
            foreach (Vector3 p in new[] { new Vector3(0, 0, 0), new Vector3(1000, 0, 0), new Vector3(0, 2000, 0) })
                model.composite.AddVertex(new MorphMeshVertex((IShapeIndex)null, p, Vector3.UnitZ));
            model.composite.AddFace(0, 1, 2);
            AssemblyPlannerLeaf leaf = new(graph.StructureID) { MeshModel = model };
            MeshAssemblyPlanner plan = new(leaf, [], []);
            if (finished)
                plan.MeshAssembledEvent.Set();
            return new MeshedStructure(graph, plan, Vector2.Zero);
        }

        /// <summary>Cell 180 with children 200 and 201, as the loader nests them; children first, as they are saved.</summary>
        static (MorphologyGraph Root, MorphologyGraph Cell, MorphologyGraph[] Children) Family()
        {
            MorphologyGraph root = new(0, Scale), cell = new(180, Scale);
            MorphologyGraph[] children = [new(200, Scale), new(201, Scale)];
            root.AddSubgraph(cell);
            foreach (MorphologyGraph child in children)
                cell.AddSubgraph(child);
            return (root, cell, children);
        }

        void Save(string name, MeshFileType type, params MeshedStructure[] structures) =>
            MeshExporter.SaveScene(InFolder(name), type, "RC1 180", structures, [], _ => RgbaColor.CornflowerBlue);

        static JsonElement[] GlbNodes(string path)
        {
            byte[] file = File.ReadAllBytes(path);
            int length = BitConverter.ToInt32(file, 12); //The JSON chunk follows the 12-byte header.
            return [.. JsonDocument.Parse(file.AsMemory(20, length)).RootElement.GetProperty("nodes").EnumerateArray()];
        }

        static string[] Names(IEnumerable<JsonElement> nodes) => [.. nodes.Select(n => n.GetProperty("name").GetString())];

        #region Choices and names

        [TestMethod]
        public void TheDialogOffersGltfFirstAndEnlargedFirst()
        {
            CollectionAssert.AreEqual(new[] { ".glb", ".glb", ".dae", ".dae" }, MeshFileType.All.Select(t => t.Extension).ToArray());
            CollectionAssert.AreEqual(new[] { 1, 1e-6, 1, 1e-6 }, MeshFileType.All.Select(t => t.Unit.Value).ToArray());

            string[] parts = MeshFileType.DialogFilter.Split('|');
            Assert.AreEqual(8, parts.Length, "a label and a pattern per type; a | inside a label would shift them");
            CollectionAssert.AreEqual(new[] { "*.glb", "*.glb", "*.dae", "*.dae" }, parts.Where((_, i) => i % 2 == 1).ToArray());
            Assert.AreEqual(4, MeshFileType.All.Select(t => t.Label).Distinct().Count());
        }

        [TestMethod]
        [DataRow(0, "a.glb", 0)]
        [DataRow(1, "a.GLB", 1)]
        [DataRow(0, "a.dae", 2)] //A typed extension decides the format, the list still decides the size.
        [DataRow(1, "a.dae", 3)]
        [DataRow(3, "a.glb", 1)]
        [DataRow(2, "a.txt", 2)]
        [DataRow(1, "a", 1)]
        public void AFileHoldsWhatItsExtensionSays(int picked, string name, int written) =>
            Assert.AreSame(MeshFileType.All[written], MeshFileType.For(picked, name));

        [TestMethod]
        [DataRow("RC1", "RC1_180.glb", 180)]
        [DataRow("RC1", "RC1_180_and_1_more.glb", 180, 476)]
        [DataRow("RC1", "RC1_180_and_2_more.glb", 180, 476, 514)]
        [DataRow(null, "180.glb", 180)]
        [DataRow("My lab: retina/2", "My_lab_retina_2_180.glb", 180)]
        public void SuggestedNameIsVolumeAndStructure(string volume, string expected, params int[] ids) =>
            Assert.AreEqual(expected, MeshFileNames.Suggested(MeshFileNames.Label(volume, [.. ids.Select(i => (ulong)i)]), ".glb"));

        [TestMethod]
        [DataRow("RC1", "RC1")]
        [DataRow("http://host.example/RC2/OData", "RC2")]
        [DataRow("https://host.example/OData/My%20volume/", "My volume")]
        [DataRow("https://host.example/OData", null)]
        [DataRow(null, null)]
        public void VolumeIsReadFromTheEndpoint(string endpoint, string volume) => Assert.AreEqual(volume, MeshFileNames.VolumeOf(endpoint));

        [TestMethod]
        public void LabelNamesTheRequestedStructuresThatWereFound()
        {
            (MorphologyGraph root, _, _) = Family();
            MeshingOptions options = new() { EndpointParam = "RC1", StructureIDs = [999, 180, 180] };

            Assert.AreEqual("RC1 180", MeshFileNames.Label(options, null, root), "999 was not found and 180 was typed twice");
            Assert.AreEqual("Retina 180", MeshFileNames.Label(options, "Retina", root), "a known volume name wins");
            options.StructureIDs = [];
            Assert.AreEqual("RC1 180", MeshFileNames.Label(options, null, root), "the default structure");
        }

        [TestMethod]
        public void TrueSizeTypesSayBlenderCannotShowThem()
        {
            MeshFileType[] trueSize = [.. MeshFileType.All.Where(t => t.Unit.Value != 1)];
            Assert.AreEqual(2, trueSize.Length);
            foreach (MeshFileType type in trueSize)
            {
                StringAssert.Contains(type.Label, "true size: too small for Blender to show");
                Assert.IsFalse(type.Label.Contains("zoom in"), "Blender hides an object this small at any zoom");
            }
        }

        [TestMethod]
        public void TheReportLinkSelectsTheFileOrOpensItsFolder()
        {
            string file = Path.Combine(_folder, "RC1_180_failed_slices.txt");
            File.WriteAllText(file, "x");
            Assert.AreEqual($"/select,\"{file}\"", MeshFileNames.ExplorerArguments(file));
            File.Delete(file);
            Assert.AreEqual($"\"{_folder}\"", MeshFileNames.ExplorerArguments(file), "a removed file opens its folder");
            Assert.IsNull(MeshFileNames.ExplorerArguments(Path.Combine(_folder, "gone", "x.txt")), "nothing to open");
        }

        #endregion

        #region What the files hold

        [TestMethod]
        public void EachTypeStatesItsScaleInTheFileAndInTheParentsName()
        {
            (_, MorphologyGraph cell, _) = Family();
            foreach (MeshFileType type in MeshFileType.All)
            {
                string name = "mesh" + type.Extension;
                Save(name, type, Structure(cell));
                bool trueSize = type.Unit.Value != 1;
                string parent = trueSize ? "RC1 180 (true size: 1 um = 0.000001 m)" : "RC1 180 (enlarged: 1 m = 1 um)";

                if (type.Extension == ".glb")
                {
                    JsonElement top = GlbNodes(InFolder(name)).Single(n => n.TryGetProperty("scale", out _));
                    Assert.AreEqual(parent, top.GetProperty("name").GetString());
                    Assert.IsTrue(top.GetProperty("scale").EnumerateArray().All(s => s.GetDouble() == type.Unit.Value));
                }
                else
                {
                    XDocument doc = XDocument.Load(InFolder(name));
                    Assert.AreEqual(parent, (string)doc.Descendants(Dae + "visual_scene").Elements(Dae + "node").Single().Attribute("name"));
                    XElement unit = doc.Descendants(Dae + "unit").Single();
                    Assert.AreEqual(type.Unit.Value, (double)unit.Attribute("meter"));
                    Assert.AreEqual(trueSize ? "micrometer" : "meter", (string)unit.Attribute("name"));
                }
            }
        }

        [TestMethod]
        public void StructuresStillMeshingAreLeftOutAndTheirChildrenStay()
        {
            (_, MorphologyGraph cell, MorphologyGraph[] children) = Family();

            Save("cell.glb", MeshFileType.All[0], Structure(children[0]), Structure(children[1], finished: false), Structure(cell));
            Save("children.glb", MeshFileType.All[0], Structure(children[0]), new MeshedStructure(children[1], null, Vector2.Zero), Structure(cell, finished: false));

            CollectionAssert.AreEquivalent(new[] { "180", "200" }, Names(GlbNodes(InFolder("cell.glb"))).Where(n => !n.StartsWith("RC1")).ToArray());
            CollectionAssert.AreEquivalent(new[] { "200" }, Names(GlbNodes(InFolder("children.glb"))).Where(n => !n.StartsWith("RC1")).ToArray());
        }

        /// <summary>The triangle's box is 1 by 2 um from the origin, so its center is (0.5, 1, 0); glTF is Y-up: (x, z, -y).</summary>
        /// <summary>Synapses stay below their cell, so a person can move or hide the cell with everything on it.</summary>
        [TestMethod]
        public void ChildrenAreNestedUnderTheirCell()
        {
            var (_, cell, children) = Family();
            Save("a.glb", MeshFileType.All[0], [.. children.Select(c => Structure(c)), Structure(cell)]);

            JsonElement[] nodes = GlbNodes(InFolder("a.glb"));
            string[] Below(JsonElement node) => Names(node.GetProperty("children").EnumerateArray().Select(i => nodes[i.GetInt32()]));
            string[] top = Below(nodes[0]);
            Assert.AreEqual(1, top.Length, "only the cell is directly below the scale parent");
            StringAssert.StartsWith(top[0], "180");
            string[] below = Below(nodes.Single(n => n.GetProperty("name").GetString() == top[0]));
            CollectionAssert.AreEquivalent(new[] { "200", "201" }, below.Select(n => n[..3]).ToArray());
        }

        [TestMethod]
        public void NothingFinishedIsNotSavedAsAnEmptyFile()
        {
            var (_, cell, _) = Family();
            Assert.ThrowsException<InvalidOperationException>(() => Save("a.glb", MeshFileType.All[0], Structure(cell, finished: false)));
            Assert.AreEqual(0, System.IO.Directory.GetFiles(_folder).Length);
        }

        [TestMethod]
        public void AStructureSitsAtItsCenterInMicrometers()
        {
            (_, MorphologyGraph cell, _) = Family();
            Save("mesh.glb", MeshFileType.All[0], Structure(cell));

            JsonElement position = GlbNodes(InFolder("mesh.glb")).Single(n => n.GetProperty("name").GetString() == "180").GetProperty("translation");
            CollectionAssert.AreEqual(new[] { 0.5, 0, -1 }, position.EnumerateArray().Select(v => v.GetDouble()).ToArray());
        }

        /// <summary>Scripts read these names: BajajMultitest.dae and one Morphology-ID.dae per structure.</summary>
        [TestMethod]
        public void TheCommandLineExportKeepsItsFileNames()
        {
            (MorphologyGraph root, MorphologyGraph cell, MorphologyGraph[] children) = Family();
            MeshingOptions options = new() { EndpointParam = "RC1", StructureIDs = [180] };

            MeshExporter.SaveAll(_folder, options, null, root, [Structure(children[0]), Structure(cell)], [], _ => RgbaColor.CornflowerBlue);

            CollectionAssert.AreEquivalent(new[] { "BajajMultitest.dae", "Morphology-180.dae", "Morphology-200.dae" },
                Directory.GetFiles(_folder).Select(Path.GetFileName).ToArray());
            XElement top = XDocument.Load(InFolder("Morphology-200.dae")).Descendants(Dae + "visual_scene").Elements(Dae + "node").Single();
            Assert.AreEqual("RC1 200 (enlarged: 1 m = 1 um)", (string)top.Attribute("name"));
        }

        #endregion

        #region Failures

        [TestMethod]
        public void TheCommandLineExportNamesTheFilesItCouldNotWrite()
        {
            (MorphologyGraph root, MorphologyGraph cell, _) = Family();
            File.WriteAllText(InFolder("Morphology-180.dae"), "older");
            using FileStream open = File.Open(InFolder("Morphology-180.dae"), FileMode.Open, FileAccess.Read, FileShare.Read);

            List<string> failures = MeshExporter.SaveAll(_folder, new MeshingOptions { EndpointParam = "RC1", StructureIDs = [180] }, null, root, [Structure(cell)], [], _ => RgbaColor.CornflowerBlue);

            StringAssert.Contains(failures.Single(), "Morphology-180.dae");
            Assert.IsTrue(File.Exists(InFolder("BajajMultitest.dae")), "the other file is written");
        }

        [TestMethod]
        public void StructuresWithoutAMeshAreNamed()
        {
            var (_, cell, children) = Family();
            Assert.IsNull(MeshRun.NotMeshed([Structure(cell)]));
            Assert.AreEqual("Structure 180 could not be meshed and is not in the files.", MeshRun.NotMeshed([Structure(children[0]), Structure(cell, finished: false)]));
            StringAssert.StartsWith(MeshRun.NotMeshed([Structure(children[0], finished: false), Structure(cell, finished: false)]), "2 structures could not be meshed and are not in the files: 180, ");
        }

        [TestMethod]
        public void AFailedSaveKeepsTheOlderFileAndLeavesNoOther()
        {
            string path = InFolder("mesh.glb");
            File.WriteAllText(path, "older");

            Assert.ThrowsException<IOException>(() => MeshExporter.WriteThenReplace(path, temporary =>
            {
                File.WriteAllText(temporary, "half");
                throw new IOException("disk");
            }));

            Assert.AreEqual("older", File.ReadAllText(path));
            Assert.AreEqual(1, Directory.GetFiles(_folder).Length, "the temporary file is removed");
        }

        [TestMethod]
        public void ASaveReplacesAnOlderFileAndMakesItsFolder()
        {
            string path = Path.Combine(_folder, "new", "mesh.glb");
            foreach (string text in new[] { "first", "second" })
                MeshExporter.WriteThenReplace(path, temporary => File.WriteAllText(temporary, text));

            Assert.AreEqual("second", File.ReadAllText(path));
            Assert.AreEqual(1, Directory.GetFiles(Path.GetDirectoryName(path)).Length);
        }

        /// <summary>The errors are real ones from Windows, so their codes are what a person would meet.</summary>
        [TestMethod]
        public void AFileOpenElsewhereIsSaidSoAndSurvives()
        {
            string path = InFolder("mesh.dae");
            File.WriteAllText(path, "older");
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Exception error = Assert.ThrowsException<IOException>(() => MeshExporter.WriteThenReplace(path, _ => Assert.Fail("must fail before writing")));
                string message = MeshFileNames.FailureMessage(path, error);
                StringAssert.Contains(message, "open in another program");
                StringAssert.Contains(message, path);
                StringAssert.Contains(message, "older file with this name was not changed");
            }
            Assert.AreEqual("older", File.ReadAllText(path));
        }

        [TestMethod]
        public void AReadOnlyFileIsSaidSoAndSurvives()
        {
            string path = InFolder("mesh.glb");
            File.WriteAllText(path, "older");
            File.SetAttributes(path, FileAttributes.ReadOnly);
            try
            {
                Exception error = Assert.ThrowsException<UnauthorizedAccessException>(() => MeshExporter.WriteThenReplace(path, t => File.WriteAllText(t, "new")));
                StringAssert.Contains(MeshFileNames.FailureMessage(path, error), "read-only");
                Assert.AreEqual("older", File.ReadAllText(path));
            }
            finally
            {
                File.SetAttributes(path, FileAttributes.Normal);
            }
        }

        /// <summary>0x80070070 is ERROR_DISK_FULL as .NET reports it; the XML writer hands it on inside its own exception.</summary>
        [TestMethod]
        public void AFullDiskIsSaidSoAlsoForCollada()
        {
            IOException full = new("There is not enough space on the disk.", unchecked((int)0x80070070));

            foreach (Exception error in new Exception[] { full, new InvalidOperationException("There was an error generating the XML document.", full) })
                StringAssert.Contains(MeshFileNames.FailureMessage(InFolder("new.dae"), error), "disk is full");
            Assert.IsFalse(MeshFileNames.FailureMessage(InFolder("new.dae"), full).Contains("older file"), "there was none");
        }

        /// <summary>Downloads may be moved to another disk, so its name is not checked; it exists on every Windows account.</summary>
        [TestMethod]
        public void SavingStartsInAnExistingFolderOutsideDocuments()
        {
            string folder = MeshExporter.DefaultOutputPath;
            Assert.IsTrue(Directory.Exists(folder), folder);
            string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            Assert.IsFalse(folder.StartsWith(documents, StringComparison.OrdinalIgnoreCase), folder);
        }

        /// <summary>
        /// Controlled folder access of Windows answers "could not find file" to a program it keeps from creating one.  The
        /// errors are simulated, because the protection is never switched on or off by a test.
        /// </summary>
        [TestMethod]
        public void AProtectedFolderIsSaidSo()
        {
            string path = InFolder("new.glb");
            foreach (Exception error in new Exception[] { new FileNotFoundException("Could not find file"), new UnauthorizedAccessException("Access is denied") })
            {
                string message = MeshFileNames.FailureMessage(path, error);
                StringAssert.Contains(message, "Windows may be protecting this folder. Save to a folder outside Documents, Pictures and Desktop, or allow Hamr in Windows Security under Ransomware protection.");
                Assert.IsFalse(message.Contains("Could not find file"));
                Assert.AreEqual($"The list was not saved: Windows may be protecting {_folder}.", MeshFileNames.ReportFailure(path, error));
            }
        }

        [TestMethod]
        public void AProtectedFolderIsSaidSoWhenAnOlderFileIsThere()
        {
            string path = InFolder("RC1_180_failed_slices.txt");
            File.WriteAllText(path, "older");
            UnauthorizedAccessException error = new("Access is denied");
            StringAssert.Contains(MeshFileNames.ReportFailure(path, error), "Windows may be protecting");
            StringAssert.Contains(MeshFileNames.FailureMessage(path, error), "Ransomware protection");
        }

        [TestMethod]
        public void SavingEachStructureAsksWithTheCountAndTheFolder()
        {
            string question = MeshFileNames.SaveEachQuestion(587, _folder);
            StringAssert.StartsWith(question, "Save each of the 587 finished structures to its own COLLADA file");
            StringAssert.Contains(question, _folder);
            StringAssert.StartsWith(MeshFileNames.SaveEachQuestion(1, _folder), "Save the finished structure to its own");
        }

        [TestMethod]
        public void SavingEachStructureSaysWhatWasSaved()
        {
            Assert.AreEqual($"Saved 1 file to\n{_folder}", MeshFileNames.SavedEach(1, _folder, []));
            string partly = MeshFileNames.SavedEach(585, _folder, ["first", "second"]);
            StringAssert.StartsWith(partly, "585 of 587 files were saved to");
            StringAssert.EndsWith(partly, "first");
        }

        [TestMethod]
        public void SavingEarlySaysHowManyAreFinished() =>
            StringAssert.StartsWith(MeshFileNames.UnfinishedQuestion(12, 40, stopped: false), "12 of 40 structures are finished. The others are still being meshed");

        [TestMethod]
        public void SavingAfterAStopDoesNotSayTheOthersAreStillMeshing() =>
            StringAssert.StartsWith(MeshFileNames.UnfinishedQuestion(12, 40, stopped: true), "12 of 40 structures are finished. The others were stopped");

        #endregion
    }
}
