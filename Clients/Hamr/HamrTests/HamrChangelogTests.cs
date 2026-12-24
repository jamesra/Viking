using Hamr;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Viking.UI.WPF.Services;

namespace HamrTests
{
    /// <summary>The changelog installed beside Hamr.exe, which Help > Change Log and a version's first start show.</summary>
    [TestClass]
    public class HamrChangelogTests
    {
        [TestMethod]
        public void TheNewestHeadingIsThisVersionAndListsItsChanges()
        {
            IReadOnlyList<ChangelogBlock> blocks = ChangelogMarkdown.Parse(File.ReadAllText(HamrChangelog.FilePath));
            List<ChangelogBlock> newest = [.. blocks.SkipWhile(b => b.Level != 2 || b.Kind != ChangelogBlockKind.Heading)];

            StringAssert.StartsWith(newest[0].PlainText, HamrText.Version + " ", "rename the heading when Hamr.csproj's version changes");
            Assert.IsTrue(newest.Skip(1).TakeWhile(b => b.Kind != ChangelogBlockKind.Heading).Any(b => b.Kind == ChangelogBlockKind.Bullet));
        }
    }
}
