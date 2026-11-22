using AnnotationService.Types;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.Serialization;
using WebAnnotationModel;
using WebAnnotationModel.Objects;

namespace WebAnnotationTests
{
    /// <summary>
    /// Verifies <see cref="StoreBaseWithKey{P,I,K,O,W}"/>'s <c>OnObjectPropertyChanged</c> handler
    /// tracks dirty objects only when the <c>DBAction</c> property changes, using an ordinal string
    /// comparison (not <c>ToLower()</c>).
    /// </summary>
    [TestClass]
    public class StoreBasePropertyChangedTests
    {
        /// <summary>
        /// Build a <see cref="PermittedStructureLinkStore"/> without its constructor (which needs a
        /// WCF endpoint) and wire up the fields the handler reads.
        /// </summary>
        private static (PermittedStructureLinkStore store, ConcurrentDictionary<PermittedStructureLinkKey, PermittedStructureLinkObj> dirty)
            CreateBareStore()
        {
            var store = (PermittedStructureLinkStore)FormatterServices.GetUninitializedObject(typeof(PermittedStructureLinkStore));

            var dirty = new ConcurrentDictionary<PermittedStructureLinkKey, PermittedStructureLinkObj>();
            typeof(PermittedStructureLinkStore).BaseType!
                .GetField("ChangedObjects", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(store, dirty);

            var idToObject = new ConcurrentDictionary<PermittedStructureLinkKey, PermittedStructureLinkObj>();
            typeof(PermittedStructureLinkStore).BaseType!
                .GetField("IDToObject", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy)!
                .SetValue(store, idToObject);

            return (store, dirty);
        }

        private static PermittedStructureLinkObj CreateObj(long sourceType, long targetType, DBACTION action)
        {
            var obj = new PermittedStructureLinkObj(sourceType, targetType, false);
            obj.DBAction = action;
            return obj;
        }

        /// <summary>
        /// Invokes the protected <c>OnObjectPropertyChanged</c> handler with the given property name.
        /// </summary>
        private static void FirePropertyChanged(PermittedStructureLinkStore store, PermittedStructureLinkObj obj, string propertyName)
        {
            var handler = typeof(PermittedStructureLinkStore).BaseType!
                .GetField("OnOBJECTPropertyChangedEventHandler", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy)!
                .GetValue(store) as PropertyChangedEventHandler;

            // If the handler field is null (uninitialized store), call the method directly via reflection.
            if (handler is null)
            {
                var method = typeof(PermittedStructureLinkStore).BaseType!
                    .GetMethod("OnObjectPropertyChanged", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy)!;
                method.Invoke(store, new object[] { obj, new PropertyChangedEventArgs(propertyName) });
            }
            else
            {
                handler(obj, new PropertyChangedEventArgs(propertyName));
            }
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
