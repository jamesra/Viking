using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.ViewModels;

namespace VikingCoreTests
{
    /// <summary>Show Tile Mesh labels a tile by its file name, never its storage host (Docs RC, 2026-12-06).</summary>
    [TestClass]
    public class TileLabelTextTests
    {
        [DataTestMethod]
        [DataRow("https://storage.example.org/RC1/TEM/0043/001/Leveled/TilePyramid/004/X003_Y007.png", "X003_Y007.png")]
        [DataRow("https://host/a/b.png?sig=secret", "b.png")]
        [DataRow(@"D:\Volumes\RC1\0043\tile.png", "tile.png")]
        [DataRow("tile.png", "tile.png")]
        [DataRow("", "")]
        [DataRow(null, "")]
        public void TileLabelText_IsTheFileName(string path, string expected) => Assert.AreEqual(expected, TileView.TileLabelText(path));
    }
}
