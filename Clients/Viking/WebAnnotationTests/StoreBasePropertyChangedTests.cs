using AnnotationService.Types;
using FsCheck;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using WebAnnotationModel;
using WebAnnotationModel.Objects;

namespace WebAnnotationTests
{
    /// <summary>
    /// Verifies how a store learns which objects its next save must send: the
    /// <see cref="WCFObjBase{T}.DBAction"/> setter raises a property-changed event, and
    /// <see cref="StoreBaseWithKey{P,I,K,O,W}"/>'s <c>OnObjectPropertyChanged</c> handler queues or drops the
    /// object when the event's name is exactly <c>DBAction</c> (an ordinal comparison, not <c>ToLower()</c>).
    /// The <c>DBActionSetter_*</c> tests go through the real setter, so they fail if the name it raises and the
    /// name the handler compares ever differ; the others call the handler with a name of the test's choosing.
    /// </summary>
    [TestClass]
    public class StoreBasePropertyChangedTests
    {
        /// <summary>
        /// Values that leave nothing to save: the store drops the object from its dirty set. Every
        /// <see cref="DBACTION"/> member belongs here or in <see cref="DirtyActions"/>.
        /// </summary>
        private static readonly DBACTION[] CleanActions = { DBACTION.NONE };

        /// <summary>
        /// Values the next save must send: the store queues the object in its dirty set.
        /// </summary>
        private static readonly DBACTION[] DirtyActions = { DBACTION.INSERT, DBACTION.UPDATE, DBACTION.DELETE };

        /// <summary>
        /// Build a <see cref="PermittedStructureLinkStore"/> without its constructor (which needs a
        /// WCF endpoint) and wire up the fields the handler reads, plus the handler delegate the
        /// skipped base constructor would have built.
        /// </summary>
        private static (PermittedStructureLinkStore store, ConcurrentDictionary<PermittedStructureLinkKey, PermittedStructureLinkObj> dirty)
            CreateBareStore()
        {
            var store = (PermittedStructureLinkStore)FormatterServices.GetUninitializedObject(typeof(PermittedStructureLinkStore));
            Type storeBase = typeof(PermittedStructureLinkStore).BaseType!;

            var dirty = new ConcurrentDictionary<PermittedStructureLinkKey, PermittedStructureLinkObj>();
            storeBase
                .GetField("ChangedObjects", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(store, dirty);

            var idToObject = new ConcurrentDictionary<PermittedStructureLinkKey, PermittedStructureLinkObj>();
            storeBase
                .GetField("IDToObject", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy)!
                .SetValue(store, idToObject);

            MethodInfo handlerMethod = storeBase
                .GetMethod("OnObjectPropertyChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;
            storeBase
                .GetField("OnOBJECTPropertyChangedEventHandler", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(store, Delegate.CreateDelegate(typeof(PropertyChangedEventHandler), store, handlerMethod));

            return (store, dirty);
        }

        /// <summary>
        /// The delegate the store subscribes to each object it holds.
        /// </summary>
        private static PropertyChangedEventHandler Handler(PermittedStructureLinkStore store) =>
            (PropertyChangedEventHandler)typeof(PermittedStructureLinkStore).BaseType!
                .GetField("OnOBJECTPropertyChangedEventHandler", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(store)!;

        /// <summary>
        /// A link no store listens to, put in <paramref name="action"/> directly on its data: the
        /// <see cref="WCFObjBase{T}.DBAction"/> setter would ignore UPDATE here, because the constructor
        /// leaves a new link INSERT.
        /// </summary>
        private static PermittedStructureLinkObj CreateObj(long sourceType, long targetType, DBACTION action)
        {
            var obj = new PermittedStructureLinkObj(sourceType, targetType, false);
            obj.GetData().DBAction = action;
            return obj;
        }

        /// <summary>
        /// A link as <paramref name="store"/> holds one loaded from the server: <see cref="DBACTION.NONE"/>,
        /// with the store's handler subscribed the way the store's add path subscribes it.
        /// </summary>
        private static PermittedStructureLinkObj CreateTrackedObj(PermittedStructureLinkStore store, long sourceType, long targetType)
        {
            var obj = new PermittedStructureLinkObj(new PermittedStructureLink { SourceTypeID = sourceType, TargetTypeID = targetType });
            obj.PropertyChanged += Handler(store);
            return obj;
        }

        /// <summary>
        /// True when <paramref name="dirty"/> holds <paramref name="obj"/> itself under its ID.
        /// </summary>
        private static bool IsQueued(ConcurrentDictionary<PermittedStructureLinkKey, PermittedStructureLinkObj> dirty, PermittedStructureLinkObj obj) =>
            dirty.TryGetValue(obj.ID, out PermittedStructureLinkObj? queued) && ReferenceEquals(queued, obj);

        /// <summary>
        /// Invokes the store's handler with the given property name, as if <paramref name="obj"/> had raised it.
        /// </summary>
        private static void FirePropertyChanged(PermittedStructureLinkStore store, PermittedStructureLinkObj obj, string propertyName) =>
            Handler(store)(obj, new PropertyChangedEventArgs(propertyName));

        /// <summary>
        /// The setter raises one changing event while the old value is still readable and one changed event once
        /// the new value is, both under <c>DBAction</c>. The store's handler reads the object's
        /// <see cref="WCFObjBase{T}.DBAction"/> during the changed event, so it needs the new value by then.
        /// </summary>
        [TestMethod]
        public void DBActionSetter_RaisesChangingThenChangedAroundTheNewValue()
        {
            var obj = new PermittedStructureLinkObj(new PermittedStructureLink { SourceTypeID = 1, TargetTypeID = 2 });
            var events = new List<string>();
            obj.PropertyChanging += (sender, e) => events.Add($"changing {e.PropertyName} {obj.DBAction}");
            obj.PropertyChanged += (sender, e) => events.Add($"changed {e.PropertyName} {obj.DBAction}");

            obj.DBAction = DBACTION.UPDATE;

            CollectionAssert.AreEqual(new[] { "changing DBAction NONE", "changed DBAction UPDATE" }, events);
        }

        /// <summary>
        /// A link that is not on the server yet stays an insert: UPDATE on it changes nothing and raises nothing,
        /// as <see cref="WCFObjBase{T}.DBAction"/> documents.
        /// </summary>
        [TestMethod]
        public void DBActionSetter_UpdateOnAnInsert_IsIgnoredWithoutAnEvent()
        {
            var obj = new PermittedStructureLinkObj(1, 2, false);
            var events = new List<string>();
            obj.PropertyChanging += (sender, e) => events.Add($"changing {e.PropertyName}");
            obj.PropertyChanged += (sender, e) => events.Add($"changed {e.PropertyName}");

            obj.DBAction = DBACTION.UPDATE;

            Assert.AreEqual(DBACTION.INSERT, obj.DBAction);
            Assert.AreEqual(0, events.Count, string.Join(", ", events));
        }

        /// <summary>
        /// Every <see cref="DBACTION"/> member, set through the real setter on an object the store listens to,
        /// queues the object or drops it according to its group. A new member fails here until it is put in
        /// <see cref="CleanActions"/> or <see cref="DirtyActions"/>.
        /// </summary>
        [TestMethod]
        public void DBActionSetter_EveryDBACTION_QueuesOrDropsTheObject()
        {
            foreach (DBACTION action in Enum.GetValues(typeof(DBACTION)))
            {
                bool clean = CleanActions.Contains(action);
                Assert.IsTrue(clean ^ DirtyActions.Contains(action),
                    $"DBACTION.{action} must be in exactly one of CleanActions and DirtyActions: decide whether a store's next save sends an object in that state.");

                var (store, dirty) = CreateBareStore();
                var obj = CreateTrackedObj(store, 1, 2);
                if (clean)
                {
                    obj.DBAction = DBACTION.DELETE;
                    Assert.IsTrue(IsQueued(dirty, obj), "Setup: DELETE should queue the object before it is cleared.");
                }

                obj.DBAction = action;

                Assert.AreEqual(action, obj.DBAction);
                Assert.AreEqual(!clean, IsQueued(dirty, obj), $"After the setter stores DBACTION.{action}.");
                Assert.AreEqual(clean ? 0 : 1, store.PendingChangeCount, $"PendingChangeCount after DBACTION.{action}.");
            }
        }

        /// <summary>
        /// For any sequence of <see cref="WCFObjBase{T}.DBAction"/> assignments over several objects, after every
        /// assignment the dirty set holds exactly the objects whose action is not NONE. The expected action follows
        /// the setter's one rule: UPDATE on an INSERT object is ignored.
        /// </summary>
        [TestMethod]
        public void DBActionSetter_AnySequence_DirtySetIsExactlyTheObjectsWithAnAction()
        {
            const int ObjectCount = 4;
            Gen<(int Index, DBACTION Action)[]> sequences = Gen.ArrayOf(
                from index in Gen.Choose(0, ObjectCount - 1)
                from action in Gen.Elements((DBACTION[])Enum.GetValues(typeof(DBACTION)))
                select (index, action));

            Prop.ForAll(
                Arb.From(sequences),
                sequence =>
                {
                    var (store, dirty) = CreateBareStore();
                    PermittedStructureLinkObj[] objs = Enumerable.Range(0, ObjectCount)
                        .Select(i => CreateTrackedObj(store, i + 1, i + 100))
                        .ToArray();
                    DBACTION[] expected = Enumerable.Repeat(DBACTION.NONE, ObjectCount).ToArray();

                    foreach (var (index, action) in sequence)
                    {
                        objs[index].DBAction = action;
                        if (!(expected[index] == DBACTION.INSERT && action == DBACTION.UPDATE))
                            expected[index] = action;

                        for (int i = 0; i < ObjectCount; i++)
                        {
                            if (objs[i].DBAction != expected[i] || IsQueued(dirty, objs[i]) != (expected[i] != DBACTION.NONE))
                                return false;
                        }

                        if (store.PendingChangeCount != expected.Count(a => a != DBACTION.NONE))
                            return false;
                    }

                    return true;
                })
                .QuickCheckThrowOnFailure();
        }

        [TestMethod]
        public void DBAction_NonNone_AddsToChangedObjects()
        {
            var (store, dirty) = CreateBareStore();
            var obj = CreateObj(1, 2, DBACTION.UPDATE);

            FirePropertyChanged(store, obj, "DBAction");

            Assert.IsTrue(dirty.ContainsKey(obj.ID), "Object should appear in ChangedObjects after DBAction set to UPDATE.");
        }

        [TestMethod]
        public void DBAction_None_RemovesFromChangedObjects()
        {
            var (store, dirty) = CreateBareStore();
            var obj = CreateObj(1, 2, DBACTION.UPDATE);
            dirty.TryAdd(obj.ID, obj);

            obj.GetData().DBAction = DBACTION.NONE;
            FirePropertyChanged(store, obj, "DBAction");

            Assert.IsFalse(dirty.ContainsKey(obj.ID), "Object should be removed from ChangedObjects when DBAction is NONE.");
        }

        /// <summary>
        /// A property change event for any property other than <c>DBAction</c> must not alter
        /// <see cref="StoreBaseWithKey{P,I,K,O,W}.ChangedObjects"/>.
        /// </summary>
        [TestMethod]
        public void OtherPropertyName_DoesNotTrackObject()
        {
            var (store, dirty) = CreateBareStore();
            var obj = CreateObj(3, 4, DBACTION.INSERT);

            FirePropertyChanged(store, obj, "Notes");

            Assert.AreEqual(0, dirty.Count, "A property change for 'Notes' should not add to ChangedObjects.");
        }

        /// <summary>
        /// The comparison is ordinal, not case-insensitive: a hypothetical lowercase <c>"dbaction"</c>
        /// must not match, proving the handler uses <c>nameof</c> / exact string rather than
        /// <c>ToLower()</c>.
        /// </summary>
        [TestMethod]
        public void LowercasePropertyName_DoesNotMatch()
        {
            var (store, dirty) = CreateBareStore();
            var obj = CreateObj(5, 6, DBACTION.DELETE);

            FirePropertyChanged(store, obj, "dbaction");

            Assert.AreEqual(0, dirty.Count, "Lowercase 'dbaction' should not match the ordinal comparison.");
        }
    }
}
