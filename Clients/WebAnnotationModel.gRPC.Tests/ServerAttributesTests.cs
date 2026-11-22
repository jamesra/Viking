using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Xml;
using FsCheck;
using Geometry;
using Google.Protobuf.WellKnownTypes;
using NUnit.Framework;
using Viking.AnnotationServiceTypes.gRPC.V1;
using Viking.AnnotationServiceTypes.gRPC.V1.Protos;
using Viking.AnnotationServiceTypes.Interfaces;
using WebAnnotationModel.gRPC.Converters;
using WebAnnotationModel.Objects;
using CoordinateSpace = Viking.gRPC.Geometry.V1.CoordinateSpace;

namespace WebAnnotationModel.gRPC.Tests
{
    /// <summary>
    /// Pins that every server-to-client converter and updater reads the server's attribute string through
    /// <see cref="ServerAttributes"/>: a string the parser rejects (the SQL <c>xml</c> column also stores fragments with
    /// several roots) leaves the object with no attributes instead of throwing out of the batch or refresh, and every
    /// other string reads exactly as <see cref="ObjAttributeParser.ParseAttributes"/> reads it.
    /// </summary>
    [TestFixture]
    public class ServerAttributesTests
    {
        private const string Valid = "<Structure><Attrib Name=\"Rod\" Value=\"2\"/><Attrib Name=\"Bipolar\"/></Structure>";
        private const string Square = "POLYGON ((0 0, 20 0, 20 20, 0 20, 0 0))";

        private static readonly DateTime Loaded = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime Refreshed = new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc);

        /// <summary>Strings <see cref="ObjAttributeParser.ParseAttributes"/> throws <see cref="XmlException"/> on.</summary>
        private static readonly string[] Unparsable =
        {
            "<Attrib Name=\"Rod\"/><Attrib Name=\"Bipolar\"/>",
            "<Structure><Attrib Name=\"Rod\"/>",
            "<Structure>&bogus;</Structure>",
        };

        private static IEnumerable<string> UnparsableCases() => Unparsable;

        private static string[] Read(IEnumerable<ObjAttribute> attributes) =>
            attributes.Select(a => a.Name + "=" + a.Value).OrderBy(s => s, StringComparer.Ordinal).ToArray();

        /// <summary>The parser's reading, or none when it rejects the string.</summary>
        private static List<ObjAttribute> Expected(string attributes)
        {
            try
            {
                return ObjAttributeParser.ParseAttributes(attributes);
            }
            catch (XmlException)
            {
                return new List<ObjAttribute>();
            }
        }

        /// <summary>
        /// What an object holds after being given <see cref="Expected"/>: its attribute set keeps one entry per name.
        /// </summary>
        private static string[] ExpectedOnObject(string attributes)
        {
            var reference = new StructureObj(1, 1);
            reference.SetAttributes(Expected(attributes)).GetAwaiter().GetResult();
            return Read(reference.Attributes);
        }

        private static Structure ServerStructure(string attributes, DateTime modified) => new Structure
        {
            Id = 30,
            TypeId = 1,
            Label = "label",
            Attributes = attributes,
            LastModified = Timestamp.FromDateTime(modified),
            Created = Timestamp.FromDateTime(Loaded),
        };

        private static StructureType ServerType(string attributes) => new StructureType
        {
            Id = 3,
            Name = "name",
            Code = "C",
            Attributes = attributes,
        };

        private static Location ServerLocation(string attributes, DateTime modified) => new Location
        {
            Id = 5,
            ParentId = 30,
            Section = 7,
            MosaicGeometry = Square.ParseWKT().ToShape(LocationType.POLYGON, CoordinateSpace.Mosaic, null),
            VolumeGeometry = Square.ParseWKT().ToShape(LocationType.POLYGON, CoordinateSpace.Volume, null),
            Attributes = attributes,
            LastModified = Timestamp.FromDateTime(modified),
        };

        private static T Plain<T>(Dictionary<string, object> values) where T : class
        {
            T proxy = DispatchProxy.Create<T, PropertyProxy>();
            ((PropertyProxy)(object)proxy).Values = values;
            return proxy;
        }

        [TestCaseSource(nameof(UnparsableCases))]
        public void Parser_RejectsTheUnparsableCases(string attributes) =>
            Assert.Throws<XmlException>(() => ObjAttributeParser.ParseAttributes(attributes));

        [TestCaseSource(nameof(UnparsableCases))]
        public void Converters_ReadUnparsableAttributesAsNone(string attributes)
        {
            Assert.That(new StructureServerToClientConverter().Convert(ServerStructure(attributes, Loaded)).Attributes, Is.Empty);
            Assert.That(new StructureTypeServerToClientConverter().Convert(ServerType(attributes)).Attributes, Is.Empty);
            Assert.That(new LocationServerToClientConverter().Convert(ServerLocation(attributes, Loaded)).Attributes, Is.Empty);

            IStructure structure = Plain<IStructure>(new Dictionary<string, object>
                { [nameof(IStructure.ID)] = 30L, [nameof(IStructure.TypeID)] = 1L, [nameof(IStructure.Attributes)] = attributes });
            Assert.That(new StructureServerToClientConverter().Convert(structure).Attributes, Is.Empty);

            IStructureType type = Plain<IStructureType>(new Dictionary<string, object>
                { [nameof(IStructureType.ID)] = 3L, [nameof(IStructureType.Attributes)] = attributes });
            Assert.That(new StructureTypeServerToClientConverter().Convert(type).Attributes, Is.Empty);
        }

        [TestCaseSource(nameof(UnparsableCases))]
        public async Task Updaters_ReplaceAttributesWithNoneWhenTheRefreshIsUnparsable(string attributes)
        {
            StructureObj structure = new StructureServerToClientConverter().Convert(ServerStructure(Valid, Loaded));
            await new StructureServerToClientUpdater().Update(structure, ServerStructure(attributes, Refreshed));
            Assert.That(structure.Attributes, Is.Empty);

            StructureTypeObj type = new StructureTypeServerToClientConverter().Convert(ServerType(Valid));
            await new StructureTypeServerToClientUpdater().Update(type, ServerType(attributes));
            Assert.That(type.Attributes, Is.Empty);

            LocationObj location = new LocationServerToClientConverter().Convert(ServerLocation(Valid, Loaded));
            await new LocationServerToClientUpdater().Update(location, ServerLocation(attributes, Refreshed));
            Assert.That(location.Attributes, Is.Empty);
        }

        [Test]
        public void Converters_ReadValidAttributes()
        {
            string[] expected = { "Bipolar=", "Rod=2" };
            Assert.That(Read(new StructureServerToClientConverter().Convert(ServerStructure(Valid, Loaded)).Attributes), Is.EqualTo(expected));
            Assert.That(Read(new StructureTypeServerToClientConverter().Convert(ServerType(Valid)).Attributes), Is.EqualTo(expected));
            Assert.That(Read(new LocationServerToClientConverter().Convert(ServerLocation(Valid, Loaded)).Attributes), Is.EqualTo(expected));
        }

        [Test]
        public void InterfaceConverters_ReadValidAttributes()
        {
            string[] expected = { "Bipolar=", "Rod=2" };
            IStructure structure = Plain<IStructure>(new Dictionary<string, object>
                { [nameof(IStructure.ID)] = 30L, [nameof(IStructure.TypeID)] = 1L, [nameof(IStructure.Attributes)] = Valid });
            Assert.That(Read(new StructureServerToClientConverter().Convert(structure).Attributes), Is.EqualTo(expected));

            IStructureType type = Plain<IStructureType>(new Dictionary<string, object>
                { [nameof(IStructureType.ID)] = 3L, [nameof(IStructureType.Attributes)] = Valid });
            Assert.That(Read(new StructureTypeServerToClientConverter().Convert(type).Attributes), Is.EqualTo(expected));
        }

        [Test]
        public void Parse_TracesWhichObjectHadUnparsableAttributes()
        {
            var listener = new RecordingListener();
            System.Diagnostics.Trace.Listeners.Add(listener);
            try
            {
                ServerAttributes.Parse(Unparsable[0], "location", 4242);
            }
            finally
            {
                System.Diagnostics.Trace.Listeners.Remove(listener);
            }

            Assert.That(listener.Lines, Has.One.Matches<string>(line =>
                line.StartsWith("WebAnnotation: Ignoring unparsable attributes on location 4242: ", StringComparison.Ordinal) &&
                line.Contains("multiple root elements")));
        }

        [Test]
        public void InterfaceConverters_ReadNullAttributesAsNone()
        {
            IStructure structure = Plain<IStructure>(new Dictionary<string, object>
                { [nameof(IStructure.ID)] = 30L, [nameof(IStructure.TypeID)] = 1L });
            Assert.That(new StructureServerToClientConverter().Convert(structure).Attributes, Is.Empty);

            IStructureType type = Plain<IStructureType>(new Dictionary<string, object> { [nameof(IStructureType.ID)] = 3L });
            Assert.That(new StructureTypeServerToClientConverter().Convert(type).Attributes, Is.Empty);
        }

        /// <summary>Arbitrary text, and concatenations of attribute-XML pieces that are well-formed only sometimes.</summary>
        private static Arbitrary<string> AttributeStrings()
        {
            string[] pieces =
            {
                "<?xml version=\"1.0\"?>", "<Structure>", "</Structure>", "<Structure/>", "<Attrib Name=\"a\" Value=\"1\"/>",
                "<Attrib Name='b'/>", "<Attrib Name=\"c\"></Attrib>", "<Attrib", "<Other/>", "<!-- note -->", "&amp;",
                "&bogus;", "&#x41;", "a=1;", "b;", " ", "<", ">", "\"", "/>",
            };
            Gen<string> xmlish = Gen.Elements(pieces).ListOf().Select(string.Concat);
            Gen<string> text = Arb.Default.String().Generator.Select(s => s ?? string.Empty);
            return Gen.OneOf(xmlish, text).ToArbitrary();
        }

        [Test]
        public void Parse_NeverThrowsAndAgreesWithTheParserWhereItReads()
        {
            Prop.ForAll(AttributeStrings(), attributes =>
                    Read(ServerAttributes.Parse(attributes, "structure", 1)).SequenceEqual(Read(Expected(attributes))) &&
                    Read(new StructureServerToClientConverter().Convert(ServerStructure(attributes, Loaded)).Attributes)
                        .SequenceEqual(ExpectedOnObject(attributes)) &&
                    Read(new LocationServerToClientConverter().Convert(ServerLocation(attributes, Loaded)).Attributes)
                        .SequenceEqual(ExpectedOnObject(attributes)))
                .QuickCheckThrowOnFailure();
        }

        private sealed class RecordingListener : System.Diagnostics.TraceListener
        {
            public List<string> Lines { get; } = new List<string>();
            public override void Write(string message) { }
            public override void WriteLine(string message) => Lines.Add(message);
        }

        /// <summary>A plain implementation of a data interface: getters return the named value or the type's default.</summary>
        public class PropertyProxy : DispatchProxy
        {
            public Dictionary<string, object> Values { get; set; } = new Dictionary<string, object>();

            protected override object Invoke(MethodInfo targetMethod, object[] args)
            {
                if (targetMethod.Name.StartsWith("get_", StringComparison.Ordinal) &&
                    Values.TryGetValue(targetMethod.Name.Substring(4), out object value))
                    return value;
                System.Type returns = targetMethod.ReturnType;
                return returns.IsValueType && returns != typeof(void) ? Activator.CreateInstance(returns) : null;
            }
        }
    }
}
