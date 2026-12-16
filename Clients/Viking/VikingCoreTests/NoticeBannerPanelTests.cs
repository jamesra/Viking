using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.UI.Controls;

namespace VikingCoreTests
{
    /// <summary>
    /// Pins the notice banner layout: at narrow and wide widths every button lies inside the banner, and the wrapped
    /// message never overlaps the buttons.
    /// </summary>
    [TestClass]
    public class NoticeBannerPanelTests
    {
        private const string Message = "Change not saved: the server did not confirm it. Viking sends unsaved changes again with each save.";

        private static NoticeBannerPanel Layout(int width)
        {
            var banner = new NoticeBannerPanel(() => { }, () => { }) { Width = width, Visible = true };
            banner.SetMessage(Message);
            banner.PerformLayout();
            return banner;
        }

        [DataTestMethod]
        [DataRow(400)]
        [DataRow(600)]
        [DataRow(900)]
        [DataRow(1400)]
        public void ButtonsAreInsideTheBannerAndClearOfTheMessage(int width)
        {
            using var banner = Layout(width);
            Control[] buttons = banner.ButtonPanel.Controls.Cast<Control>().ToArray();
            Assert.AreEqual(3, buttons.Length);

            Rectangle area = banner.ClientRectangle;
            Rectangle panel = banner.ButtonPanel.Bounds;
            Assert.IsTrue(area.Contains(panel), $"button panel {panel} outside banner {area}");
            foreach (Control button in buttons)
            {
                Rectangle inBanner = banner.RectangleToClient(banner.ButtonPanel.RectangleToScreen(button.Bounds));
                Assert.IsTrue(area.Contains(inBanner), $"{button.Text} {inBanner} outside banner {area}");
            }

            Assert.AreEqual(area.Right, panel.Right, "buttons are docked right");
            Assert.IsFalse(banner.MessageLabel.Bounds.IntersectsWith(panel), "message overlaps the buttons");
            Assert.IsTrue(banner.Height >= NoticeBannerPanel.MinimumHeight);
        }

        [TestMethod]
        public void NarrowBannerGrowsTallerThanWideBanner()
        {
            using var narrow = Layout(600);
            using var wide = Layout(1400);
            Assert.IsTrue(narrow.Height > wide.Height, $"narrow {narrow.Height}, wide {wide.Height}");
            using var veryWide = Layout(4000);
            Assert.AreEqual(veryWide.Height, wide.Height, "1400 px fits the message on one line");
        }

        [TestMethod]
        public void ResizingRefitsTheHeight()
        {
            using var banner = Layout(1400);
            int wideHeight = banner.Height;
            banner.Width = 400;
            Assert.IsTrue(banner.Height > wideHeight);
            banner.Width = 1400;
            Assert.AreEqual(wideHeight, banner.Height);
        }
    }
}
