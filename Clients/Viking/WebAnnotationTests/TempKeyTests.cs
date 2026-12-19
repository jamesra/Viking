using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WebAnnotationModel;

namespace WebAnnotationTests
{
    /// <summary>
    /// New locations, structures and structure types take a temporary ID from <c>GetTempKey</c> until the server assigns
    /// the real one on insert. The three stores share one counter, so a temporary ID never names two pending objects.
    /// </summary>
    [TestClass]
    public class TempKeyTests
    {
        /// <summary>The stores are made without their constructors, which open WCF channels; GetTempKey uses no instance state.</summary>
        private static T Uninitialized<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));

        [TestMethod]
        public void TempKeysFromAllStoresAreNegativeAndCountDownOneSharedSequence()
        {
            LocationStore locations = Uninitialized<LocationStore>();
            StructureStore structures = Uninitialized<StructureStore>();
            StructureTypeStore structureTypes = Uninitialized<StructureTypeStore>();

            List<long> keys = [];
            for (int i = 0; i < 5; i++)
            {
                keys.Add(locations.GetTempKey());
                keys.Add(structures.GetTempKey());
                keys.Add(structureTypes.GetTempKey());
                keys.Add(locations.GetTempKey());
            }

            Assert.IsTrue(keys.All(k => k < 0), "temporary IDs are negative, apart from every server ID");
            Assert.AreEqual(keys.Count, keys.Distinct().Count(), "no temporary ID is handed out twice");
            for (int i = 1; i < keys.Count; i++)
                Assert.AreEqual(keys[i - 1] - 1, keys[i], $"call {i}: each call, from any store, takes the next value of one counter");
        }
    }
}
