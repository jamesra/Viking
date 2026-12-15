using System;
using System.Data;
using System.Data.SqlClient;
using System.Linq;
using Annotation;
using AnnotationService.Types;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ServiceTest
{
    /// <summary>
    /// Pins what the service sends to the shared structure type procedures (review q002045) and what the client sees when
    /// one refuses. The procedures themselves live in the volume databases and are not run here.
    /// </summary>
    [TestClass]
    public class StructureTypeProceduresTests
    {
        [TestMethod]
        public void FieldsAreSentAsTheyAreStored()
        {
            StructureType type = new()
            {
                ParentID = null,
                Name = " Ribbon PSD ",
                Tags = ["Bipolar", "", " Ribbon "],
                StructureTags = null,
                Abstract = true,
                Color = 0x123456,
                HotKey = '\0',
            };

            SqlParameter[] p = StructureTypeProcedures.FieldParameters(type, " becca ");
            CollectionAssert.AreEqual(
                new[] { "@ParentID", "@Name", "@Notes", "@MarkupType", "@Tags", "@StructureTags", "@Abstract", "@Color", "@Code", "@HotKey", "@Username" },
                p.Select(x => x.ParameterName).ToArray(), "the procedures' parameter order");

            Assert.AreEqual(DBNull.Value, Value(p, "@ParentID"));
            Assert.AreEqual("Ribbon PSD", Value(p, "@Name"));
            Assert.AreEqual("Bipolar;Ribbon", Value(p, "@Tags"));
            Assert.AreEqual("", Value(p, "@StructureTags"));
            Assert.AreEqual(SqlDbType.Xml, p.Single(x => x.ParameterName == "@Tags").SqlDbType);
            Assert.AreEqual(true, Value(p, "@Abstract"));
            Assert.AreEqual("\0", Value(p, "@HotKey"), "no hotkey is CHAR(0), as stored since DBVersion 91");
            Assert.AreEqual("becca", Value(p, "@Username"));
        }

        [TestMethod]
        public void RefusalsNameTheTypeAndAMissingTypeIsNotAFault()
        {
            StructureType type = new() { ID = 35, Name = "Post-Synaptic Density", ParentID = 7 };
            StringAssert.Contains(StructureTypeProcedures.FaultFor(StructureTypeProcedures.NameUsed, type).Message, "already named \"Post-Synaptic Density\"");
            StringAssert.Contains(StructureTypeProcedures.FaultFor(StructureTypeProcedures.ParentMissing, type).Message, "parent type #7");
            StringAssert.Contains(StructureTypeProcedures.FaultFor(StructureTypeProcedures.NotShared, type).Message, "(#35) was not saved");
            Assert.IsNotNull(StructureTypeProcedures.FaultFor(StructureTypeProcedures.ParentCycle, type));
            Assert.IsNotNull(StructureTypeProcedures.FaultFor(StructureTypeProcedures.NotShared, type));
            Assert.IsNull(StructureTypeProcedures.FaultFor(StructureTypeProcedures.TypeMissing, type));
            Assert.IsNull(StructureTypeProcedures.FaultFor(2627, type), "other SQL errors pass through unchanged");
        }

        [TestMethod]
        public void LinkRuleRefusalsNameBothTypes()
        {
            PermittedStructureLink link = new() { SourceTypeID = 34, TargetTypeID = 35 };
            StringAssert.Contains(StructureTypeProcedures.LinkFaultFor(StructureTypeProcedures.RuleExists, link).Message, "#34 to type #35 was not added");
            Assert.IsNotNull(StructureTypeProcedures.LinkFaultFor(StructureTypeProcedures.TypeMissing, link));
            Assert.IsNotNull(StructureTypeProcedures.LinkFaultFor(StructureTypeProcedures.NotShared, link));
            Assert.IsNull(StructureTypeProcedures.LinkFaultFor(2627, link));
        }

        private static object Value(SqlParameter[] parameters, string name) => parameters.Single(x => x.ParameterName == name).Value;
    }
}
