using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Viking.AnnotationServiceTypes.gRPC.V1.Protos;
using Viking.AnnotationServiceTypes.Interfaces;
using WebAnnotationModel.gRPC.Converters;
using WebAnnotationModel.Objects;

namespace WebAnnotationModel.gRPC.Tests
{
    /// <summary>
    /// Obsolete structure types (review q002050: types are never deleted, a delete marks them obsolete) arrive from the
    /// server, are left out where a type is chosen for a new structure, and are never queued for Save.
    /// </summary>
    [TestFixture]
    public class ObsoleteStructureTypeTests
    {
        private static StructureType Proto(long id, bool obsolete) =>
            new() { Id = id, Name = $"Type {id}", Code = "T", Notes = "", Obsolete = obsolete };

        [Test]
        public void TheConverterReadsObsoleteAndTheFilterDropsIt()
        {
            StructureTypeObj current = new StructureTypeServerToClientConverter().Convert(Proto(1, false));
            StructureTypeObj obsolete = new StructureTypeServerToClientConverter().Convert(Proto(2, true));

            Assert.That(obsolete.Obsolete, Is.True);
            Assert.That(obsolete.DBAction, Is.EqualTo(DBACTION.NONE));
            Assert.That(StructureTypeObj.OfferedForNewStructures([current, obsolete, null]).ToArray(), Is.EqualTo(new[] { current }));
        }

        [Test]
        public async Task ARefreshMarksACachedTypeObsoleteWithoutQueuingASave()
        {
            StructureTypeObj cached = new StructureTypeServerToClientConverter().Convert(Proto(3, false));

            bool changed = await new StructureTypeServerToClientUpdater().Update(cached, Proto(3, true));

            Assert.That(changed, Is.True);
            Assert.That(cached.Obsolete, Is.True);
            Assert.That(cached.DBAction, Is.EqualTo(DBACTION.NONE));
        }
    }
}
