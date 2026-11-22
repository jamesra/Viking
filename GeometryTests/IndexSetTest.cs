using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections;
using System.Linq;

namespace GeometryTests
{
    [TestClass]
    public class IndexSetTest
    {
        [TestMethod]
        public void ContinuousIndexSetTests()
        {
            int startIndex = 5;
            int count = 10;
            ContinuousIndexSet set = new(startIndex, count);

            Assert.AreEqual(5, set[0]);
            Assert.AreEqual(14, set[set.Count - 1]);

            Assert.AreEqual(14, set.Max());
            Assert.AreEqual(5, set.Min());
        }

        [TestMethod]
        public void IndexSetTests()
        {
            int startIndex = 5;
            int count = 10;
            long[] indicies = new long[count];
            for (int i = 0; i < count; i++)
            {
                indicies[i] = startIndex + i;
            }

            IndexSet set = new(indicies);

            Assert.AreEqual(5, set[0]);
            Assert.AreEqual(14, set[set.Count - 1]);

        }

        [TestMethod]
        public void ContinuousWrappedIndexSetTests()
        {
            int startIndex = 5;
            int minIndex = 1;
            int maxIndex = 10;

            FiniteWrappedIndexSet set = new(minIndex, maxIndex, startIndex);

            Assert.AreEqual(5, set[0]);
            Assert.AreEqual(4, set[set.Count - 1]);

            Assert.AreEqual(maxIndex - 1, set.Max());
            Assert.AreEqual(minIndex, set.Min());
        }

        /// <summary>
        /// Lists a set through its indexer, the way mesh code walks a ring by position.
        /// </summary>
        private static long[] ByIndexer(IIndexSet set) => Enumerable.Range(0, set.Count).Select(i => set[i]).ToArray();

        /// <summary>
        /// Positive modulus: the value the wrapped sets are specified to return for <paramref name="offset"/> steps from
        /// <paramref name="start"/> in a ring of <paramref name="count"/> values starting at zero.
        /// </summary>
        private static long RingValue(long start, long offset, long count, bool reverse)
        {
            long raw = reverse ? start - offset : start + offset;
            return ((raw % count) + count) % count;
        }

        [TestMethod]
        public void FiniteWrappedIndexSet_ListsRingFromStartForwardAndReversed()
        {
            FiniteWrappedIndexSet forward = new(0, 5, 2);
            FiniteWrappedIndexSet reversed = new(0, 5, 2, reverse: true);

            CollectionAssert.AreEqual(new long[] { 2, 3, 4, 0, 1 }, ByIndexer(forward));
            CollectionAssert.AreEqual(new long[] { 2, 3, 4, 0, 1 }, forward.ToArray());
            CollectionAssert.AreEqual(new long[] { 2, 1, 0, 4, 3 }, ByIndexer(reversed));
            CollectionAssert.AreEqual(new long[] { 2, 1, 0, 4, 3 }, reversed.ToArray());
        }

        [TestMethod]
        public void FiniteWrappedIndexSet_ReverseTogglesDirectionAndStaysFinite()
        {
            FiniteWrappedIndexSet forward = new(0, 5, 2);

            IIndexSet reversed = forward.Reverse();
            Assert.IsInstanceOfType(reversed, typeof(FiniteWrappedIndexSet));
            CollectionAssert.AreEqual(new long[] { 2, 1, 0, 4, 3 }, ByIndexer(reversed));

            IIndexSet restored = reversed.Reverse();
            CollectionAssert.AreEqual(ByIndexer(forward), ByIndexer(restored));
        }

        [TestMethod]
        public void FiniteWrappedIndexSet_ThrowsOutsideZeroToCount()
        {
            FiniteWrappedIndexSet forward = new(0, 5, 2);
            FiniteWrappedIndexSet reversed = new(0, 5, 2, reverse: true);

            Assert.ThrowsException<ArgumentOutOfRangeException>(() => _ = forward[-1]);
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => _ = forward[forward.Count]);
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => _ = reversed[-1]);
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => _ = reversed[reversed.Count]);
        }

        [TestMethod]
        public void FiniteWrappedIndexSet_EveryStartVisitsEveryValueOnce()
        {
            for (int count = 1; count <= 8; count++)
            {
                for (int start = 0; start < count; start++)
                {
                    foreach (bool reverse in new[] { false, true })
                    {
                        FiniteWrappedIndexSet set = new(0, count, start, reverse);

                        Assert.AreEqual(count, set.Count);
                        Assert.AreEqual(start, set[0]);
                        for (int i = 0; i < count; i++)
                            Assert.AreEqual(RingValue(start, i, count, reverse), set[i], $"count {count} start {start} reverse {reverse} index {i}");

                        CollectionAssert.AreEquivalent(Enumerable.Range(0, count).Select(v => (long)v).ToArray(), set.ToArray());
                    }
                }
            }
        }

        [TestMethod]
        public void FiniteWrappedIndexSet_RejectsStartOutsideRange()
        {
            Assert.ThrowsException<ArgumentException>(() => new FiniteWrappedIndexSet(0, 5, 5));
            Assert.ThrowsException<ArgumentException>(() => new FiniteWrappedIndexSet(0, 5, -1));
            Assert.ThrowsException<ArgumentException>(() => new FiniteWrappedIndexSet(5, 0, 2));
        }

        [TestMethod]
        public void InfiniteSequentialIndexSet_WrapsNegativeAndOverRangeIndices()
        {
            InfiniteSequentialIndexSet forward = new(0, 5, 2);
            InfiniteSequentialIndexSet reversed = new(0, 5, 2, reverse: true);

            for (long index = -12; index <= 12; index++)
            {
                Assert.AreEqual(RingValue(2, index, 5, false), forward[index], $"forward index {index}");
                Assert.AreEqual(RingValue(2, index, 5, true), reversed[index], $"reversed index {index}");
            }

            Assert.AreEqual(1, forward[-1]);
            Assert.AreEqual(3, reversed[-1]);
            Assert.AreEqual(forward[0], forward[5]);
            Assert.AreEqual(reversed[0], reversed[5]);
        }

        [TestMethod]
        public void InfiniteSequentialIndexSet_IntAndLongIndexersAgree()
        {
            InfiniteSequentialIndexSet set = new(0, 5, 3);

            for (int index = -7; index <= 7; index++)
                Assert.AreEqual(set[(long)index], set[index]);
        }

        [TestMethod]
        public void InfiniteSequentialIndexSet_ReverseTogglesDirection()
        {
            InfiniteSequentialIndexSet forward = new(0, 5, 2);

            IIndexSet reversed = forward.Reverse();
            CollectionAssert.AreEqual(new long[] { 2, 1, 0, 4, 3 }, ByIndexer(reversed));
            Assert.AreEqual(3, reversed[-1], "a reversed infinite set still wraps");
            CollectionAssert.AreEqual(ByIndexer(forward), ByIndexer(reversed.Reverse()));
        }

        [TestMethod]
        public void InfiniteSequentialIndexSet_IncrementShiftsRangeAndStart()
        {
            InfiniteSequentialIndexSet set = new(0, 5, 2);

            IIndexSet shifted = set.IncrementStartingIndex(10);

            Assert.AreEqual(5, shifted.Count);
            CollectionAssert.AreEqual(new long[] { 12, 13, 14, 10, 11 }, ByIndexer(shifted));
            CollectionAssert.AreEqual(new long[] { 2, 3, 4, 0, 1 }, ByIndexer(set), "the original is not modified");
        }

        [TestMethod]
        public void InfiniteIndexSet_MapsRingPositionsThroughTheArray()
        {
            long[] values = [7, 11, 1, 4, 32];
            InfiniteIndexSet forward = new(values, 3);
            InfiniteIndexSet reversed = new(values, 3, reverse: true);

            CollectionAssert.AreEqual(new long[] { 4, 32, 7, 11, 1 }, ByIndexer(forward));
            CollectionAssert.AreEqual(new long[] { 4, 1, 11, 7, 32 }, ByIndexer(reversed));
            CollectionAssert.AreEqual(new long[] { 4, 32, 7, 11, 1 }, forward.ToArray());

            for (long index = -12; index <= 12; index++)
            {
                Assert.AreEqual(values[RingValue(3, index, 5, false)], forward[index], $"forward index {index}");
                Assert.AreEqual(values[RingValue(3, index, 5, true)], reversed[index], $"reversed index {index}");
            }

            Assert.AreEqual(1, forward[-1]);
            Assert.AreEqual(32, forward[6]);
        }

        [TestMethod]
        public void InfiniteIndexSet_ReverseTogglesDirectionAndKeepsValues()
        {
            long[] values = [7, 11, 1, 4, 32];
            InfiniteIndexSet forward = new(values, 3);

            IIndexSet reversed = forward.Reverse();

            Assert.IsInstanceOfType(reversed, typeof(InfiniteIndexSet));
            CollectionAssert.AreEqual(new long[] { 4, 1, 11, 7, 32 }, ByIndexer(reversed));
            CollectionAssert.AreEqual(ByIndexer(forward), ByIndexer(reversed.Reverse()));
        }

        [TestMethod]
        public void InfiniteIndexSet_IncrementAddsToEveryValueButKeepsOrder()
        {
            long[] values = [7, 11, 1, 4, 32];
            InfiniteIndexSet forward = new(values, 3);
            InfiniteIndexSet reversed = new(values, 3, reverse: true);

            IIndexSet shiftedForward = forward.IncrementStartingIndex(100);
            IIndexSet shiftedReversed = reversed.IncrementStartingIndex(100);

            CollectionAssert.AreEqual(new long[] { 104, 132, 107, 111, 101 }, ByIndexer(shiftedForward));
            CollectionAssert.AreEqual(new long[] { 104, 101, 111, 107, 132 }, ByIndexer(shiftedReversed));
            CollectionAssert.AreEqual(new long[] { 7, 11, 1, 4, 32 }, values, "the source array is not modified");
        }

        [TestMethod]
        public void InfiniteIndexSet_IntArrayConstructorMatchesLongArray()
        {
            int[] intValues = [7, 11, 1, 4, 32];
            long[] longValues = [7, 11, 1, 4, 32];

            InfiniteIndexSet fromInts = new(intValues, 3, reverse: true);
            InfiniteIndexSet fromLongs = new(longValues, 3, reverse: true);

            for (long index = -7; index <= 7; index++)
                Assert.AreEqual(fromLongs[index], fromInts[index]);
        }

        [TestMethod]
        public void ContinuousIndexSet_ReversedListsStartPlusCountDownToStart()
        {
            ContinuousIndexSet forward = new(5, 4);
            ContinuousIndexSet reversed = new(5, 4, reverse: true);

            CollectionAssert.AreEqual(new long[] { 5, 6, 7, 8 }, ByIndexer(forward));
            CollectionAssert.AreEqual(new long[] { 5, 6, 7, 8 }, forward.ToArray());
            CollectionAssert.AreEqual(new long[] { 8, 7, 6, 5 }, ByIndexer(reversed));
            CollectionAssert.AreEqual(new long[] { 8, 7, 6, 5 }, ByIndexer(forward.Reverse()));
            CollectionAssert.AreEqual(new long[] { 5, 6, 7, 8 }, ByIndexer(reversed.Reverse()));
        }

        [TestMethod]
        public void ContinuousIndexSet_FromZeroReversedEnumerationMatchesIndexer()
        {
            ContinuousIndexSet reversed = new(0, 4, reverse: true);

            CollectionAssert.AreEqual(new long[] { 3, 2, 1, 0 }, reversed.ToArray());
            CollectionAssert.AreEqual(ByIndexer(reversed), reversed.ToArray());
        }

        [TestMethod]
        public void ContinuousIndexSet_IncrementShiftsStartAndKeepsDirection()
        {
            ContinuousIndexSet forward = new(5, 4);
            ContinuousIndexSet reversed = new(5, 4, reverse: true);

            CollectionAssert.AreEqual(new long[] { 15, 16, 17, 18 }, ByIndexer(forward.IncrementStartingIndex(10)));
            CollectionAssert.AreEqual(new long[] { 18, 17, 16, 15 }, ByIndexer(reversed.IncrementStartingIndex(10)));
            CollectionAssert.AreEqual(new long[] { 0, 1, 2, 3 }, ByIndexer(forward.IncrementStartingIndex(-5)));
            CollectionAssert.AreEqual(new long[] { 5, 6, 7, 8 }, ByIndexer(forward), "the original is not modified");
        }

        [TestMethod]
        public void ContinuousIndexSet_ThrowsOutsideZeroToCount()
        {
            ContinuousIndexSet set = new(5, 4);
            ContinuousIndexSet reversed = new(5, 4, reverse: true);

            Assert.ThrowsException<IndexOutOfRangeException>(() => _ = set[-1]);
            Assert.ThrowsException<IndexOutOfRangeException>(() => _ = set[4]);
            Assert.ThrowsException<IndexOutOfRangeException>(() => _ = reversed[-1]);
            Assert.ThrowsException<IndexOutOfRangeException>(() => _ = reversed[4]);
        }

        [TestMethod]
        public void IndexSet_CopiesItsInputArray()
        {
            long[] source = [9, 4, 7];
            IndexSet set = new(source);

            source[0] = -1;
            source[2] = -1;

            CollectionAssert.AreEqual(new long[] { 9, 4, 7 }, ByIndexer(set));
        }

        [TestMethod]
        public void IndexSet_ReverseAndIncrementReturnNewSetsAndLeaveOriginalUnchanged()
        {
            IndexSet set = new([9, 4, 7]);

            IIndexSet reversed = set.Reverse();
            IIndexSet shifted = set.IncrementStartingIndex(10);

            CollectionAssert.AreEqual(new long[] { 7, 4, 9 }, ByIndexer(reversed));
            CollectionAssert.AreEqual(new long[] { 19, 14, 17 }, ByIndexer(shifted));
            CollectionAssert.AreEqual(new long[] { 9, 4, 7 }, ByIndexer(set));
            CollectionAssert.AreEqual(new long[] { 9, 4, 7 }, set.ToArray());
            CollectionAssert.AreEqual(new long[] { 9, 4, 7 }, ((IEnumerable)set).Cast<long>().ToArray());
            CollectionAssert.AreEqual(new long[] { 9, 4, 7 }, ByIndexer(reversed.Reverse()));
        }
    }
}
