using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Geometry;
using Google.Protobuf.WellKnownTypes;
using NUnit.Framework;
using Viking.AnnotationServiceTypes.gRPC.V1;
using Viking.AnnotationServiceTypes.gRPC.V1.Protos;
using Viking.AnnotationServiceTypes.Interfaces;
using WebAnnotationModel.gRPC.Converters;
using WebAnnotationModel.Objects;
using WebAnnotationModel.ServerInterface;
using CoordinateSpace = Viking.gRPC.Geometry.V1.CoordinateSpace;

namespace WebAnnotationModel.gRPC.Tests
{
    /// <summary>
    /// Pins that a tag edit is a local edit like any other field: toggling, adding or removing a tag on a cached
    /// location or structure queues it for Save, the next Save sends the new tags, and a server refresh that arrives
    /// before the Save keeps them (decision D-StructureRefreshPendingEdit). Tags the server sends are not edits.
    /// Runs without a server; the update RPC is a fake that records what it is sent.
    /// </summary>
    [TestFixture]
    public class AttributeEditSaveTests
    {
        private const string Square = "POLYGON ((0 0, 10 0, 10 10, 0 10, 0 0))";
        private const string ServerTags = "<Structure><Attrib Name=\"Server\" /></Structure>";
        private static readonly DateTime Loaded = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime Refreshed = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);

        private static string[] TagNames(IEnumerable<ObjAttribute> attributes) =>
            attributes.Select(a => a.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

        private static string[] TagNames(string xml) => TagNames(ObjAttributeParser.ParseAttributes(xml));

        private static StructureStore StructureStoreRecording(List<Structure> sent)
        {
            var client = StructureStoreRegionQueryTests.FakeInterface<IServerAnnotationsClient<long, IStructure, ICreateStructureAndLocationRequestParameter, ICreateStructureResponseParameter>>
                .Create("UpdateAsync", args =>
                {
                    sent.AddRange(((IEnumerable<IStructure>)args[0]).Cast<Structure>());
                    return Task.FromResult(new UpdateResults<long, IStructure>());
                });
            var factory = StructureStoreRegionQueryTests.FakeInterface<IServerAnnotationsClientFactory<IServerAnnotationsClient<long, IStructure, ICreateStructureAndLocationRequestParameter, ICreateStructureResponseParameter>>>
                .Create("GetOrCreate", _ => client);
            return new StructureStore(factory, null, new StructureClientToServerConverter(), null, null, null, null);
        }

        private static LocationStore LocationStoreRecording(List<Location> sent)
        {
            var client = StructureStoreRegionQueryTests.FakeInterface<IServerAnnotationsClient<long, ILocation, ILocation, ILocation>>
                .Create("UpdateAsync", args =>
                {
                    sent.AddRange(((IEnumerable<ILocation>)args[0]).Cast<Location>());
                    return Task.FromResult(new UpdateResults<long, ILocation>());
                });
            var factory = StructureStoreRegionQueryTests.FakeInterface<IServerAnnotationsClientFactory<IServerAnnotationsClient<long, ILocation, ILocation, ILocation>>>
                .Create("GetOrCreate", _ => client);
            return new LocationStore(factory, null, new LocationClientToServerConverter(), null, null, null);
        }

        /// <summary>A structure as a load leaves it in the store: the server's tag, DBAction NONE.</summary>
        private static async Task<StructureObj> LoadedStructure(StructureStore store, long id)
        {
            StructureObj obj = store.GetOrAdd(id, key => new StructureObj(key, 1), out _);
            await obj.SetAttributes(ObjAttributeParser.ParseAttributes(ServerTags));
            obj.DBAction = DBACTION.NONE;
            return obj;
        }

        /// <summary>A location as a load leaves it in the store: the server's tag, DBAction NONE.</summary>
        private static async Task<LocationObj> LoadedLocation(LocationStore store, long id)
        {
            LocationObj obj = store.GetOrAdd(id, key => new LocationObj(key, 2)
            {
                TypeCode = LocationType.POLYGON,
                MosaicShape = Square.ParseWKT(),
                VolumeShape = Square.ParseWKT(),
                DBAction = DBACTION.NONE,
            }, out _);
            await new LocationServerToClientUpdater().Update(obj, ServerLocation(id, ServerTags, Loaded));
            Assert.That(obj.LastModified, Is.EqualTo(Loaded));
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE));
            return obj;
        }

        private static Location ServerLocation(long id, string tags, DateTime modified) =>
            new Location
            {
                Id = id,
                ParentId = 2,
                MosaicGeometry = Square.ParseWKT().ToShape(LocationType.POLYGON, CoordinateSpace.Mosaic, null),
                VolumeGeometry = Square.ParseWKT().ToShape(LocationType.POLYGON, CoordinateSpace.Volume, null),
                Username = "server user",
                Attributes = tags,
                LastModified = Timestamp.FromDateTime(modified),
            };

        private static Structure ServerStructure(long id, string tags) =>
            new Structure
            {
                Id = id,
                TypeId = 1,
                Label = "server label",
                Notes = string.Empty,
                Username = "server user",
                Attributes = tags,
                Created = Timestamp.FromDateTime(Loaded),
                LastModified = Timestamp.FromDateTime(Refreshed),
            };

        [Test]
        public async Task StructureTagToggle_IsSentByTheNextSave()
        {
            var sent = new List<Structure>();
            StructureStore store = StructureStoreRecording(sent);
            StructureObj obj = await LoadedStructure(store, 5);

            await obj.ToggleAttribute("Bipolar");
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.UPDATE), "a tag edit queues the structure for Save");

            Assert.That(await store.Save(CancellationToken.None), Is.True);

            Assert.That(sent.Select(s => s.Id), Is.EqualTo(new[] { 5L }));
            Assert.That(TagNames(sent[0].Attributes), Is.EqualTo(new[] { "Bipolar", "Server" }));
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE));
        }

        [Test]
        public async Task LocationTagToggle_IsSentByTheNextSave()
        {
            var sent = new List<Location>();
            LocationStore store = LocationStoreRecording(sent);
            LocationObj obj = await LoadedLocation(store, 7);

            await obj.ToggleAttribute("Untraceable");
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.UPDATE), "a tag edit queues the location for Save");

            Assert.That(await store.Save(CancellationToken.None), Is.True);

            Assert.That(sent.Select(l => l.Id), Is.EqualTo(new[] { 7L }));
            Assert.That(TagNames(sent[0].Attributes), Is.EqualTo(new[] { "Server", "Untraceable" }));
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE));
        }

        /// <summary>The structure property page replaces the whole tag list.</summary>
        [Test]
        public async Task StructureEditAttributes_IsSentByTheNextSave()
        {
            var sent = new List<Structure>();
            StructureStore store = StructureStoreRecording(sent);
            StructureObj obj = await LoadedStructure(store, 4);

            await obj.EditAttributes(new[] { new ObjAttribute("Rod", "2") });
            await store.Save(CancellationToken.None);

            Assert.That(TagNames(sent.Single().Attributes), Is.EqualTo(new[] { "Rod" }));
        }

        /// <summary>
        /// OK on the structure Properties dialog assigns the notes the Notes page shows; when the user did not change
        /// them, Save sends nothing, so the viewer is not stamped as the structure's Last Editor.
        /// </summary>
        [Test]
        public async Task UnchangedNotesAssignment_SaveSendsNothing()
        {
            var sent = new List<Structure>();
            StructureStore store = StructureStoreRecording(sent);
            StructureObj obj = await LoadedStructure(store, 14);
            await new StructureServerToClientUpdater().Update(obj, ServerStructure(14, ServerTags));
            Assert.That(obj.Notes, Is.Empty);
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE));

            obj.Notes = string.Empty;
            await store.Save(CancellationToken.None);

            Assert.That(sent, Is.Empty);
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE));
        }

        [Test]
        public async Task TagToggledOff_IsSentByTheNextSave()
        {
            var sent = new List<Structure>();
            StructureStore store = StructureStoreRecording(sent);
            StructureObj obj = await LoadedStructure(store, 6);

            await obj.ToggleAttribute("Server");
            await store.Save(CancellationToken.None);

            Assert.That(TagNames(sent.Single().Attributes), Is.Empty);
        }

        [Test]
        public async Task AddAndRemoveAttribute_QueueOnlyWhenTheTagsChange()
        {
            var store = StructureStoreRecording(new List<Structure>());
            StructureObj structure = await LoadedStructure(store, 8);
            var locations = LocationStoreRecording(new List<Location>());
            LocationObj location = await LoadedLocation(locations, 9);

            await structure.RemoveAttributeAsync(new ObjAttribute("Absent", null));
            await location.RemoveAttributeAsync(new ObjAttribute("Absent", null));
            Assert.That(structure.DBAction, Is.EqualTo(DBACTION.NONE), "removing a tag the structure lacks is not an edit");
            Assert.That(location.DBAction, Is.EqualTo(DBACTION.NONE), "removing a tag the location lacks is not an edit");

            await structure.AddAttributeAsync(new ObjAttribute("Server", "other value"));
            await location.AddAttributeAsync(new ObjAttribute("Server", "other value"));
            Assert.That(structure.DBAction, Is.EqualTo(DBACTION.NONE), "adding a tag the structure has is not an edit");
            Assert.That(location.DBAction, Is.EqualTo(DBACTION.NONE), "adding a tag the location has is not an edit");

            await structure.AddAttributeAsync(new ObjAttribute("Rod", "2"));
            await location.AddAttributeAsync(new ObjAttribute("Rod", "2"));
            Assert.That(structure.DBAction, Is.EqualTo(DBACTION.UPDATE));
            Assert.That(location.DBAction, Is.EqualTo(DBACTION.UPDATE));

            structure.DBAction = DBACTION.NONE;
            location.DBAction = DBACTION.NONE;
            await structure.RemoveAttributeAsync(new ObjAttribute("Rod", "2"));
            await location.RemoveAttributeAsync(new ObjAttribute("Rod", "2"));
            Assert.That(structure.DBAction, Is.EqualTo(DBACTION.UPDATE));
            Assert.That(location.DBAction, Is.EqualTo(DBACTION.UPDATE));
        }

        [Test]
        public async Task ServerTags_AreNotEdits()
        {
            var store = StructureStoreRecording(new List<Structure>());
            StructureObj obj = await LoadedStructure(store, 10);

            await new StructureServerToClientUpdater().Update(obj, ServerStructure(10, "<Structure><Attrib Name=\"Other\" /></Structure>"));

            Assert.That(TagNames(obj.Attributes), Is.EqualTo(new[] { "Other" }));
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE));
        }

        [Test]
        public async Task StructureTagEdit_Refresh_KeepsTheUsersTagsAndAppliesTheRest()
        {
            var store = StructureStoreRecording(new List<Structure>());
            StructureObj obj = await LoadedStructure(store, 11);
            await obj.ToggleAttribute("Bipolar");

            await new StructureServerToClientUpdater().Update(obj, ServerStructure(11, ServerTags));

            Assert.That(TagNames(obj.Attributes), Is.EqualTo(new[] { "Bipolar", "Server" }));
            Assert.That(obj.Label, Is.EqualTo("server label"));
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.UPDATE));
        }

        [Test]
        public async Task LocationTagEdit_Refresh_KeepsTheUsersTagsAndDoesNotStampTheRow()
        {
            var locations = LocationStoreRecording(new List<Location>());
            LocationObj obj = await LoadedLocation(locations, 12);
            await obj.ToggleAttribute("Untraceable");

            Location refresh = ServerLocation(12, ServerTags, Refreshed);
            refresh.Terminal = true;
            await new LocationServerToClientUpdater().Update(obj, refresh);

            Assert.That(TagNames(obj.Attributes), Is.EqualTo(new[] { "Server", "Untraceable" }));
            Assert.That(obj.Terminal, Is.True, "fields the user did not edit take the server's value");
            Assert.That(obj.LastModified, Is.EqualTo(Loaded), "a row merged in part is not stamped as current");
            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.UPDATE));
        }

        [Test]
        public async Task TagEditThenSave_Refresh_TakesTheServersTags()
        {
            var sent = new List<Location>();
            LocationStore locations = LocationStoreRecording(sent);
            LocationObj obj = await LoadedLocation(locations, 13);
            await obj.ToggleAttribute("Untraceable");
            await locations.Save(CancellationToken.None);

            await new LocationServerToClientUpdater().Update(obj, ServerLocation(13, ServerTags, Refreshed));

            Assert.That(TagNames(obj.Attributes), Is.EqualTo(new[] { "Server" }), "the edit was saved; it is no longer pending");
            Assert.That(obj.LastModified, Is.EqualTo(Refreshed));
        }
    }
}
