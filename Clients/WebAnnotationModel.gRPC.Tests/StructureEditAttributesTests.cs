using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FsCheck;
using NUnit.Framework;
using Viking.AnnotationServiceTypes.gRPC.V1.Protos;
using Viking.AnnotationServiceTypes.Interfaces;
using WebAnnotationModel.gRPC.Converters;
using WebAnnotationModel.Objects;
using WebAnnotationModel.ServerInterface;

namespace WebAnnotationModel.gRPC.Tests
{
    /// <summary>
    /// Pins that <see cref="StructureObj.EditAttributes"/> (the structure General property page, on every OK or Apply)
    /// is an edit only when the tags would be stored differently, as the WCF client's Attributes setter compares the
    /// XML: pressing OK without changing a tag must not queue the structure, or the gRPC service stamps the viewer as
    /// its Last Editor. The page hands in copies of the tags, so a changed value is a different value here.
    /// </summary>
    [TestFixture]
    public class StructureEditAttributesTests
    {
        private static ObjAttribute[] Copy(IEnumerable<ObjAttribute> attributes) =>
            attributes.Select(a => new ObjAttribute(a.Name, a.Value)).ToArray();

        /// <summary>A structure as a load leaves it: the given tags, DBAction NONE.</summary>
        private static async Task<StructureObj> Loaded(params ObjAttribute[] tags)
        {
            var obj = new StructureObj(41, 1);
            await obj.SetAttributes(tags);
            obj.DBAction = DBACTION.NONE;
            return obj;
        }

        [Test]
        public async Task SameTags_IsNotAnEdit()
        {
            StructureObj obj = await Loaded(new ObjAttribute("Bipolar", ""), new ObjAttribute("Rod", "2"));

            await obj.EditAttributes(Copy(obj.Attributes));

            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE));
        }

        [Test]
        public async Task NoTags_AssignedNoTags_IsNotAnEdit()
        {
            StructureObj obj = await Loaded();

            await obj.EditAttributes(new ObjAttribute[0]);

            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE));
        }

        /// <summary>A tag with no value and one with an empty value are stored the same (no Value attribute).</summary>
        [Test]
        public async Task NullAndEmptyValue_AreTheSameTag()
        {
            StructureObj obj = await Loaded(new ObjAttribute("Bipolar", null));

            await obj.EditAttributes(new[] { new ObjAttribute("Bipolar", "") });

            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE));
        }

        [Test]
        public async Task ChangedValue_QueuesTheStructureForSave()
        {
            StructureObj obj = await Loaded(new ObjAttribute("Rod", "2"));
            ObjAttribute[] edited = Copy(obj.Attributes);
            edited[0].Value = "3";

            await obj.EditAttributes(edited);

            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.UPDATE));
            Assert.That(obj.Attributes.Single().Value, Is.EqualTo("3"));
        }

        [Test]
        public async Task RemovedTag_QueuesTheStructureForSave()
        {
            StructureObj obj = await Loaded(new ObjAttribute("Bipolar", ""), new ObjAttribute("Rod", "2"));

            await obj.EditAttributes(Copy(obj.Attributes).Take(1));

            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.UPDATE));
            Assert.That(obj.Attributes.Select(a => a.Name), Is.EqualTo(new[] { "Bipolar" }));
        }

        /// <summary>
        /// Apply leaves the property page open with the tags it handed in. A value typed into one of them afterwards
        /// must not reach the structure until the next OK or Apply, which must then see it as an edit.
        /// </summary>
        [Test]
        public async Task HandedInTagsChangedAfterwards_AreNotTheStructuresTags()
        {
            StructureObj obj = await Loaded(new ObjAttribute("Rod", "2"));
            ObjAttribute[] pageTags = Copy(obj.Attributes);
            pageTags[0].Value = "3";
            await obj.EditAttributes(pageTags);
            obj.DBAction = DBACTION.NONE;

            pageTags[0].Value = "4";

            Assert.That(obj.Attributes.Single().Value, Is.EqualTo("3"));

            await obj.EditAttributes(pageTags);

            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.UPDATE));
            Assert.That(obj.Attributes.Single().Value, Is.EqualTo("4"));
        }

        /// <summary>A later tag with a name already in the list is dropped, as tag adds are; the rest is compared.</summary>
        [Test]
        public async Task DuplicateName_KeepsTheFirst()
        {
            StructureObj obj = await Loaded(new ObjAttribute("Rod", "2"));

            await obj.EditAttributes(new[] { new ObjAttribute("Rod", "2"), new ObjAttribute("Rod", "9") });

            Assert.That(obj.DBAction, Is.EqualTo(DBACTION.NONE));
            Assert.That(obj.Attributes.Single().Value, Is.EqualTo("2"));
        }

        /// <summary>OK on an unchanged General page: the next Save sends nothing.</summary>
        [Test]
        public async Task UnchangedTags_SaveSendsNothing()
        {
            var sent = new List<Structure>();
            var client = StructureStoreRegionQueryTests.FakeInterface<IServerAnnotationsClient<long, IStructure, ICreateStructureAndLocationRequestParameter, ICreateStructureResponseParameter>>
                .Create("UpdateAsync", args =>
                {
                    sent.AddRange(((IEnumerable<IStructure>)args[0]).Cast<Structure>());
                    return Task.FromResult(new UpdateResults<long, IStructure>());
                });
            var factory = StructureStoreRegionQueryTests.FakeInterface<IServerAnnotationsClientFactory<IServerAnnotationsClient<long, IStructure, ICreateStructureAndLocationRequestParameter, ICreateStructureResponseParameter>>>
                .Create("GetOrCreate", _ => client);
            var store = new StructureStore(factory, null, new StructureClientToServerConverter(), null, null, null, null);
            StructureObj obj = store.GetOrAdd(42, key => new StructureObj(key, 1), out _);
            await obj.SetAttributes(new[] { new ObjAttribute("Server", "") });
            obj.DBAction = DBACTION.NONE;

            await obj.EditAttributes(Copy(obj.Attributes));
            await store.Save(CancellationToken.None);

            Assert.That(sent, Is.Empty);
        }

        private static Arbitrary<ObjAttribute[]> Tags() =>
            Gen.ListOf(Gen.Elements("A", "B", "C"))
                .SelectMany(names => Gen.ListOf(names.Count(), Gen.Elements<string>(null, "", "1", "2")),
                    (names, values) => names.Zip(values, (n, v) => new ObjAttribute(n, v)).ToArray())
                .ToArbitrary();

        /// <summary>An edit exactly when the stored XML of the de-duplicated tags differs.</summary>
        [Test]
        public void EditAttributes_IsAnEditExactlyWhenTheStoredTagsDiffer()
        {
            Prop.ForAll(Tags(), Tags(), (before, after) =>
                {
                    StructureObj obj = Loaded(Copy(before)).GetAwaiter().GetResult();
                    string beforeXml = obj.Attributes.ToXml();
                    obj.EditAttributes(Copy(after)).GetAwaiter().GetResult();
                    string afterXml = after.GroupBy(a => a.Name).Select(g => g.First()).ToXml();
                    DBACTION expected = beforeXml == afterXml ? DBACTION.NONE : DBACTION.UPDATE;
                    return obj.DBAction == expected && obj.Attributes.ToXml() == afterXml;
                })
                .QuickCheckThrowOnFailure();
        }
    }
}
