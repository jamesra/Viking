using System.Globalization;
using System.Xml.Linq;
using MeasurementExtension;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SIMeasurement;

namespace VikingCoreTests
{
    /// <summary>
    /// Pins that <see cref="Global"/> reads the server-supplied UnitsPerPixel independent of the UI culture.
    /// </summary>
    [TestClass]
    public class MeasurementGlobalScaleParsingTests
    {
        private static XElement Volume(string unitsPerPixel) =>
            new XElement("Volume",
                new XElement("Scale",
                    new XAttribute("UnitsPerPixel", unitsPerPixel),
                    new XAttribute("UnitsOfMeasure", "nm")));

        private static void AssertParsesUnderCulture(string cultureName)
        {
            CultureInfo saved = CultureInfo.CurrentCulture;
            double savedScale = Global._UnitsPerPixel;
            SILengthUnits savedUnit = Global._UnitOfMeasure;
            bool savedKnown = Global._ScaleKnown;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo(cultureName);
                Global._ScaleKnown = false;
                Assert.IsTrue(Global.GetScaleFromXML(Volume("2.5")));
                Assert.IsTrue(Global.ScaleKnown, "a volume's Scale element makes the scale known");
                Assert.AreEqual(2.5, Global._UnitsPerPixel, 0);
                Assert.IsTrue(Global.GetScaleFromXML(Volume("0.0025")));
                Assert.AreEqual(0.0025, Global._UnitsPerPixel, 0);
            }
            finally
            {
                CultureInfo.CurrentCulture = saved;
                Global._UnitsPerPixel = savedScale;
                Global._UnitOfMeasure = savedUnit;
                Global._ScaleKnown = savedKnown;
            }
        }

        [TestMethod]
        public void GetScaleFromXML_CommaDecimalCulture_ParsesInvariantNumber() => AssertParsesUnderCulture("de-DE");

        [TestMethod]
        public void GetScaleFromXML_NoScaleElement_LeavesScaleUnknown()
        {
            bool savedKnown = Global._ScaleKnown;
            try
            {
                Global._ScaleKnown = false;
                Assert.IsFalse(Global.GetScaleFromXML(new XElement("Volume")));
                Assert.IsFalse(Global.ScaleKnown);
            }
            finally
            {
                Global._ScaleKnown = savedKnown;
            }
        }

        [TestMethod]
        public void GetScaleFromXML_InvariantCulture_ParsesNumber() => AssertParsesUnderCulture("en-US");
    }
}
