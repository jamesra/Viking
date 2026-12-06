using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Globalization;
using System.Threading;

namespace GeometryTests
{
    /// <summary>
    /// Pins <see cref="ArrayToStringExtensions"/>: the text is machine-read (Matlab files, Box.ToString), so numbers use
    /// the invariant culture whatever the current culture is, and ToMatlab honours its format argument.
    /// </summary>
    [TestClass]
    public class ArrayToStringExtensionsTests
    {
        private static T UnderCulture<T>(string name, System.Func<T> f)
        {
            var saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo(name);
                return f();
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [TestMethod]
        public void ToCSV_UsesDecimalPointUnderCommaCulture()
        {
            Assert.AreEqual("1.50, 2.25", UnderCulture("de-DE", () => new[] { 1.5, 2.25 }.ToCSV()));
        }

        [TestMethod]
        public void ToMatlab_UsesDecimalPointUnderCommaCulture()
        {
            Assert.AreEqual("[1.50 2.25]", UnderCulture("de-DE", () => new[] { 1.5, 2.25 }.ToMatlab()));
        }

        [TestMethod]
        public void ToMatlab_HonoursFormat()
        {
            Assert.AreEqual("[1.500 2.250]", new[] { 1.5, 2.25 }.ToMatlab("F3"));
        }
    }
}
