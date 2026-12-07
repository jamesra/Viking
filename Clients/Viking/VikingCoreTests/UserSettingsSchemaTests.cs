using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Xml;
using System.Xml.Schema;

namespace VikingCoreTests
{
    /// <summary>
    /// Guards <c>WebAnnotationUserSettings.xsd</c>, the default <c>UserSettings.xml</c>,
    /// and the generated LinqToXsd class <c>webannotationusersettings.cs</c> against
    /// undetected schema drift.
    ///
    /// <para>Both tests locate files using <see cref="ChangelogTests.FindRepositoryRoot"/>
    /// so they run from any build output folder.  They cover the XSD→XML and XSD→C#
    /// edges that the type system cannot see: a structural or enum-value error in
    /// <c>UserSettings.xml</c> would silently drop the affected actions at startup, and
    /// a regeneration miss would leave the runtime parser unable to handle valid XML.</para>
    /// </summary>
    [TestClass]
    public class UserSettingsSchemaTests
    {
        /// <summary>
        /// The default <c>UserSettings.xml</c> must be valid per <c>WebAnnotationUserSettings.xsd</c>.
        /// Viking parses this file at startup: a structural error makes the whole file unreadable (no hotkeys), and an
        /// <c>AnnotationType</c> value Viking does not recognise makes its shortcut show a warning instead of placing anything
        /// (<c>AnnotationExtensions.TryGetLocationType</c>).
        /// </summary>
        [TestMethod]
        public void DefaultUserSettingsXmlIsValidPerSchema()
        {
            string root = ChangelogTests.FindRepositoryRoot();
            string xsdPath = Path.Combine(root, "Clients", "Viking", "WebAnnotation", "WebAnnotationUserSettings.xsd");
            string xmlPath = Path.Combine(root, "Clients", "Viking", "WebAnnotation", "UserSettings.xml");

            if (!File.Exists(xsdPath) || !File.Exists(xmlPath))
                Assert.Inconclusive("UserSettings source files not found above the test binary folder.");

            XmlSchemaSet schemas = new XmlSchemaSet();
            schemas.Add(null, xsdPath);
            schemas.Compile();

            List<string> errors = new List<string>();
            XmlReaderSettings settings = new XmlReaderSettings
            {
                ValidationType = ValidationType.Schema,
                Schemas = schemas,
                ValidationFlags = XmlSchemaValidationFlags.ReportValidationWarnings
            };
            settings.ValidationEventHandler += (_, e) => errors.Add(e.Message);

            using (XmlReader reader = XmlReader.Create(xmlPath, settings))
                while (reader.Read()) { }

            Assert.AreEqual(0, errors.Count,
                "UserSettings.xml does not conform to WebAnnotationUserSettings.xsd:\n" +
                string.Join("\n", errors));
        }

        /// <summary>
        /// The schema allows AnnotationType values (Polygon, Polyline, Point, Ellipse) that placing and converting do not
        /// handle: a create action with one logs "Could not find commands" and places nothing. The shipped file uses only
        /// the handled ones (Docs RC, 2026-12-06).
        /// </summary>
        [TestMethod]
        public void DefaultUserSettingsUseOnlyHandledAnnotationTypes()
        {
            string[] handled = ["Circle", "OpenCurve", "ClosedCurve", "CurvePolygon"];
            List<string> bad = [];
            foreach (var attribute in LoadDefaultUserSettings().Descendants().Attributes("AnnotationType"))
                if (System.Array.IndexOf(handled, attribute.Value) < 0)
                    bad.Add($"{attribute.Parent!.Name.LocalName} {attribute.Parent.Attribute("Name")?.Value}: {attribute.Value}");

            Assert.AreEqual(0, bad.Count, "AnnotationType values Viking does not place:\n" + string.Join("\n", bad));
        }

        /// <summary>
        /// A hotkey names its action; two actions of one element type with the same Name make the hotkey ambiguous (the
        /// first is used).
        /// </summary>
        [TestMethod]
        public void DefaultUserSettingsActionNamesAreUniquePerType()
        {
            var actions = LoadDefaultUserSettings().Descendants().Where(e => e.Parent?.Name.LocalName == "Actions");
            string[] repeats = [.. actions
                .GroupBy(e => (e.Name.LocalName, Name: e.Attribute("Name")?.Value))
                .Where(g => g.Count() > 1)
                .Select(g => $"{g.Key.LocalName} \"{g.Key.Name}\" x{g.Count()}")];

            Assert.AreEqual(0, repeats.Length, "Repeated action names:\n" + string.Join("\n", repeats));
        }

        private static System.Xml.Linq.XDocument LoadDefaultUserSettings()
        {
            string root = ChangelogTests.FindRepositoryRoot();
            return System.Xml.Linq.XDocument.Load(Path.Combine(root, "Clients", "Viking", "WebAnnotation", "UserSettings.xml"));
        }

        /// <summary>
        /// Every global element name, attribute name defined on a global element, and
        /// <c>AnnotationType</c> enum value in <c>WebAnnotationUserSettings.xsd</c> must
        /// appear as a quoted string literal in the generated LinqToXsd file
        /// <c>webannotationusersettings.cs</c>.
        ///
        /// <para>A missing name means the XSD was updated without regenerating the C# file.
        /// The runtime parser would then fail to match elements by name, causing silent data
        /// loss or unexpected validation rejections for users who customise their
        /// <c>UserSettings.xml</c>.</para>
        /// </summary>
        [TestMethod]
        public void GeneratedCsFileContainsAllSchemaElementsAttributesAndEnumValues()
        {
            string root = ChangelogTests.FindRepositoryRoot();
            string xsdPath = Path.Combine(root, "Clients", "Viking", "WebAnnotation", "WebAnnotationUserSettings.xsd");
            string csPath = Path.Combine(root, "Clients", "Viking", "WebAnnotation", "webannotationusersettings.cs");

            if (!File.Exists(xsdPath) || !File.Exists(csPath))
                Assert.Inconclusive("WebAnnotation schema or generated LinqToXsd file not found above the test binary folder.");

            XmlSchemaSet schemas = new XmlSchemaSet();
            schemas.Add(null, xsdPath);
            schemas.Compile();

            string csText = File.ReadAllText(csPath);
            List<string> missing = new List<string>();

            // All global element names must appear as quoted strings in the generated class
            // (the element dictionary registration uses them as XName literals).
            foreach (XmlQualifiedName qn in schemas.GlobalElements.Names)
            {
                if (!csText.Contains("\"" + qn.Name + "\""))
                    missing.Add("element: " + qn.Name);
            }

            // Enum facet values in named global simple types (AnnotationType) must appear
            // as quoted string literals in the TypeDefinition array.
            foreach (XmlSchemaObject typeObj in schemas.GlobalTypes.Values)
            {
                if (typeObj is XmlSchemaSimpleType simpleType &&
                    simpleType.Content is XmlSchemaSimpleTypeRestriction restriction)
                {
                    foreach (XmlSchemaObject facet in restriction.Facets)
                    {
                        if (facet is XmlSchemaEnumerationFacet ef && ef.Value != null &&
                            !csText.Contains("\"" + ef.Value + "\""))
                        {
                            missing.Add("enum value: " + ef.Value);
                        }
                    }
                }
            }

            // Attribute names declared on each global element's inline complex type must
            // appear as quoted strings (each maps to an XName.Get call in the generated property).
            foreach (XmlSchemaObject elemObj in schemas.GlobalElements.Values)
            {
                if (elemObj is XmlSchemaElement elem &&
                    elem.ElementSchemaType is XmlSchemaComplexType complexType)
                {
                    foreach (XmlSchemaObject attrObj in complexType.Attributes)
                    {
                        if (attrObj is XmlSchemaAttribute attr && attr.Name != null &&
                            !csText.Contains("\"" + attr.Name + "\""))
                        {
                            missing.Add("attribute '" + attr.Name + "' on element " + elem.Name);
                        }
                    }
                }
            }

            Assert.AreEqual(0, missing.Count,
                "The following schema names are absent from webannotationusersettings.cs " +
                "(XSD was updated without regenerating the C# file from it):\n" +
                string.Join("\n", missing));
        }
    }
}
