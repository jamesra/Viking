using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using Viking.AnnotationServiceTypes.gRPC.V1.Protos;
using Viking.AnnotationServiceTypes.Interfaces;
using WebAnnotationModel.gRPC.Converters;
using WebAnnotationModel.Objects;

namespace WebAnnotationModel.gRPC.Tests
{
    /// <summary>
    /// Pins how <see cref="StructureTypeServerToClientUpdater"/> treats a cached structure type with unsaved local
    /// edits, as <see cref="StructureRefreshPendingEditTests"/> does for structures (decision
    /// D-StructureRefreshPendingEdit): an edited field keeps the user's value, the rest take the server's, and the
    /// queued DBAction is left as it was. Runs without a server.
    /// </summary>
    [TestFixture]
    public class StructureTypeRefreshPendingEditTests
    {
        private const long Id = 3;
        private const long CachedParentId = 1;
        private const long ServerParentId = 2;

        private readonly StructureTypeServerToClientUpdater _updater = new StructureTypeServerToClientUpdater();

        private static StructureTypeObj CachedType()
        {
            var obj = new StructureTypeObj(Id)
            {
                Name = "cached name",
                Code = "C",
                Notes = "cached notes",
                Color = 0xFF0000FFu,
                ParentID = CachedParentId,
            };
            obj.DBAction = DBACTION.NONE;
            return obj;
        }

        private static StructureType ServerType(string name = "server name") =>
            new StructureType
            {
                Id = Id,
                Name = name,
                Code = "S",
                Notes = "server notes",
                Color = 0xFF00FF00u,
                ParentId = ServerParentId,
            };

        [TestCase(nameof(StructureTypeObj.Name))]
        [TestCase(nameof(StructureTypeObj.Code))]
        [TestCase(nameof(StructureTypeObj.Notes))]
        [TestCase(nameof(StructureTypeObj.Color))]
        [TestCase(nameof(StructureTypeObj.ParentID))]
        public async Task EachEditableField_EditedLocally_SurvivesRefresh(string field)
        {
            StructureTypeObj obj = CachedType();
            switch (field)
            {
                case nameof(StructureTypeObj.Name): obj.Name = "user name"; break;
                case nameof(StructureTypeObj.Code): obj.Code = "U"; break;
                case nameof(StructureTypeObj.Notes): obj.Notes = "user notes"; break;
                case nameof(StructureTypeObj.Color): obj.Color = 0xFFFF0000u; break;
                case nameof(StructureTypeObj.ParentID): obj.ParentID = null; break;
            }

            bool changed = await _updater.Update(obj, ServerType());

            Assert.That(changed, Is.True);
            Assert.That(obj.Name, Is.EqualTo(field == nameof(StructureTypeObj.Name) ? "user name" : "server name"));
            Assert.That(obj.Code, Is.EqualTo(field == nameof(StructureTypeObj.Code) ? "U" : "S"));
            Assert.That(obj.Notes, Is.EqualTo(field == nameof(StructureTypeObj.Notes) ? "user notes" : "server notes"));
            Assert.That(obj.Color, Is.EqualTo(field == nameof(StructureTypeObj.Color) ? 0xFFFF0000u : 0xFF00FF00u));
            Assert.That(obj.ParentID, Is.EqualTo(field == nameof(StructureTypeObj.ParentID) ? (long?)null : ServerParentId));
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.UPDATE), "the user's edit is still queued for Save");
        }

        [Test]
        public async Task PendingEdit_ServerTypeWithoutParent_BecomesRoot()
        {
            StructureTypeObj obj = CachedType();
            obj.Name = "user name";
            StructureType server = ServerType();
            server.ClearParentId();

            await _updater.Update(obj, server);

            Assert.That(obj.ParentID, Is.Null);
            Assert.That(obj.Name, Is.EqualTo("user name"));
        }

        [Test]
        public async Task PendingEdit_RefreshWithTheSameValues_ReportsNoChange()
        {
            StructureTypeObj obj = CachedType();
            obj.Name = "server name";
            obj.Code = "S";
            obj.Notes = "server notes";
            obj.Color = 0xFF00FF00u;
            obj.ParentID = ServerParentId;

            bool changed = await _updater.Update(obj, ServerType());

            Assert.That(changed, Is.False);
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.UPDATE));
        }

        [Test]
        public async Task EditThenSave_Refresh_OverwritesEveryField()
        {
            StructureTypeObj obj = CachedType();
            obj.Name = "user name";
            obj.DBAction = DBACTION.NONE; // what the store does once Save succeeds

            await _updater.Update(obj, ServerType());

            Assert.That(obj.Name, Is.EqualTo("server name"));
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE));
        }

        [Test]
        public async Task PendingEdit_RefreshValuesAreNotRecordedAsEdits()
        {
            StructureTypeObj obj = CachedType();
            obj.Notes = "user notes";

            await _updater.Update(obj, ServerType(name: "first"));
            await _updater.Update(obj, ServerType(name: "second"));

            Assert.That(obj.Name, Is.EqualTo("second"), "a name the updater applied is not a local edit");
            Assert.That(obj.Notes, Is.EqualTo("user notes"));
        }

        [Test]
        public async Task PendingDelete_Refresh_StaysQueuedForDelete()
        {
            StructureTypeObj obj = CachedType();
            obj.DBAction = DBACTION.DELETE;

            await _updater.Update(obj, ServerType());

            Assert.That(obj.Name, Is.EqualTo("server name"));
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.DELETE), "a refresh must not turn a queued delete into an update");
        }

        [Test]
        public void AbstractOrAllowedShapesEdit_QueuesForSave()
        {
            StructureTypeObj abstractEdit = CachedType();
            abstractEdit.Abstract = true;
            StructureTypeObj shapesEdit = CachedType();
            shapesEdit.AllowedShapes = 3;

            Assert.That(abstractEdit.DBAction, Is.EqualTo(DBACTION.UPDATE));
            Assert.That(shapesEdit.DBAction, Is.EqualTo(DBACTION.UPDATE));
        }

        /// <summary>
        /// Every property a caller can set is merged per field by the updater, is one the updater does not copy from the
        /// server at all, or is DBAction itself. A new public setter fails here until it is placed.
        /// </summary>
        [Test]
        public void EveryPublicSetter_IsClassified()
        {
            string[] mergedByUpdater =
            {
                nameof(StructureTypeObj.Name), nameof(StructureTypeObj.Code), nameof(StructureTypeObj.Notes),
                nameof(StructureTypeObj.Color), nameof(StructureTypeObj.ParentID),
            };
            string[] notCopiedByUpdater = { nameof(StructureTypeObj.Abstract), nameof(StructureTypeObj.AllowedShapes) };
            string[] routedThroughParentID = { nameof(StructureTypeObj.Parent) };
            string[] changeTracking = { nameof(StructureTypeObj.DBAction) };

            string[] publicSetters = typeof(StructureTypeObj)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.SetMethod?.IsPublic == true)
                .Select(p => p.Name)
                .ToArray();

            Assert.That(publicSetters,
                Is.EquivalentTo(mergedByUpdater.Concat(notCopiedByUpdater).Concat(routedThroughParentID).Concat(changeTracking)));
        }
    }
}
