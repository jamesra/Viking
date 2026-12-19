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

        /// <summary>
        /// The About.xml fallback is fetched when the volume XML has no Scale. A 404 (null document) or an HTML error
        /// body must leave the scale exactly as it was instead of throwing out of extension start.
        /// </summary>
        [TestMethod]
        public void AboutXMLFallback_MissingOrNotXml_LeavesScaleUnchanged()
        {
            double savedScale = Global._UnitsPerPixel;
            SILengthUnits savedUnit = Global._UnitOfMeasure;
            bool savedKnown = Global._ScaleKnown;
            try
            {
                Global._UnitsPerPixel = 1;
                Global._ScaleKnown = false;

                Assert.IsNull(Global.ParseXMLOrNull("<html><body>404 Not Found"));
                Assert.IsFalse(Global.GetScaleFromAboutXML(Global.ParseXMLOrNull("<html><body>404 Not Found")));
                Assert.IsFalse(Global.GetScaleFromAboutXML(null));
                Assert.AreEqual(1, Global._UnitsPerPixel, 0);
                Assert.IsFalse(Global.ScaleKnown, "no fallback document: scale stays unknown, measurements stay in pixels");
            }
            finally
            {
                Global._UnitsPerPixel = savedScale;
                Global._UnitOfMeasure = savedUnit;
                Global._ScaleKnown = savedKnown;
            }
        }

        /// <summary>A readable About.xml still sets the scale exactly as before.</summary>
        [TestMethod]
        public void AboutXMLFallback_WithScale_SetsScale()
        {
            double savedScale = Global._UnitsPerPixel;
            SILengthUnits savedUnit = Global._UnitOfMeasure;
            bool savedKnown = Global._ScaleKnown;
            try
            {
                Global._ScaleKnown = false;
                XDocument? about = Global.ParseXMLOrNull("<Volume><Scale UnitsPerPixel=\"2.18\" UnitsOfMeasure=\"nm\" /></Volume>");

                Assert.IsTrue(Global.GetScaleFromAboutXML(about));
                Assert.AreEqual(2.18, Global._UnitsPerPixel, 0);
                Assert.AreEqual(SILengthUnits.nm, Global._UnitOfMeasure);
                Assert.IsTrue(Global.ScaleKnown);
            }
            finally
            {
                Global._UnitsPerPixel = savedScale;
                Global._UnitOfMeasure = savedUnit;
                Global._ScaleKnown = savedKnown;
            }
        }
    }
}
