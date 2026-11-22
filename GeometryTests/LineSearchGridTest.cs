using FsCheck;
using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;

namespace GeometryTests
{
    /// <summary>
    /// Summary description for LineSearchGridTest
    /// </summary>
    [TestClass]
    public class LineSearchGridTest
    {
        public LineSearchGridTest()
        {
            //
            // TODO: Add constructor logic here
            //
        }

        private TestContext testContextInstance;

        /// <summary>
        ///Gets or sets the test context which provides
        ///information about and functionality for the current test run.
        ///</summary>
        public TestContext TestContext
        {
            get => testContextInstance;
            set => testContextInstance = value;
        }

        #region Additional test attributes
        //
        // You can use the following additional attributes as you write your tests:
        //
        // Use ClassInitialize to run code before running the first test in the class
        // [ClassInitialize()]
        // public static void MyClassInitialize(TestContext testContext) { }
        //
        // Use ClassCleanup to run code after all tests in a class have run
        // [ClassCleanup()]
        // public static void MyClassCleanup() { }
        //
        // Use TestInitialize to run code before running each test 
        // [TestInitialize()]
        // public void MyTestInitialize() { }
        //
        // Use TestCleanup to run code after each test has run
        // [TestCleanup()]
        // public void MyTestCleanup() { }
        //
        #endregion

        [TestMethod]
        public void LineSearchGridTestMethod()
        {
            LineSearchGrid<string> LineSearch = new(new Rectangle(-10, 10, -10, 10), 500);

            LineSegment lineA = new(new Vector2(-5, 3),
                                                        new Vector2(5, 3));
            LineSegment lineB = new(new Vector2(3, -5),
                                                        new Vector2(3, 5));
            LineSegment lineC = new(new Vector2(-6, -5),
                                                        new Vector2(-6, 5));
            LineSegment lineD = new(new Vector2(-9, 8),
                                                        new Vector2(1, -8)); //Should be in seven grid cells
            LineSegment lineE = new(new Vector2(-9, 8),
                                                        new Vector2(1, -2));

            LineSearch.Add(lineA, "A");
            LineSearch.Add(lineB, "B");
            LineSearch.Add(lineC, "C");
            LineSearch.Add(lineD, "D");
            LineSearch.Add(lineE, "E");

            string value = LineSearch.GetNearest(new Vector2(-5, 3), out Vector2 intersection, out double distance);
            Assert.AreEqual("A", value);

            value = LineSearch.GetNearest(new Vector2(-10, -10), out intersection, out distance);
            Assert.AreEqual("C", value);

            value = LineSearch.GetNearest(new Vector2(7, 4), out intersection, out distance);
            Assert.AreEqual("A", value);

            value = LineSearch.GetNearest(new Vector2(3.5, 6), out intersection, out distance);
            Assert.AreEqual("B", value);
        }

        private static readonly Rectangle VolumeBounds = new(0, 100_000, 0, 100_000);

        /// <summary>
        /// A segment inside <see cref="VolumeBounds"/>: diagonal, vertical or horizontal, because
        /// <c>GetCoordsForLine</c> takes a different branch for each. Endpoints are whole pixels, so they never fall
        /// within <see cref="Tolerance.Epsilon"/> of each other.
        /// </summary>
        private static Gen<LineSegment> VolumeLine =>
            (from kind in Gen.Choose(0, 2)
             from x1 in Gen.Choose(1, 99_999)
             from y1 in Gen.Choose(1, 99_999)
             from x2 in Gen.Choose(1, 99_999)
             from y2 in Gen.Choose(1, 99_999)
             select (kind, a: new Vector2(x1, y1), b: new Vector2(kind == 1 ? x1 : x2, kind == 2 ? y1 : y2)))
            .Where(t => t.a != t.b)
            .Select(t => new LineSegment(t.a, t.b));

        /// <summary>
        /// How each generated line enters and leaves the grid: added with <c>Add</c> or <c>TryAdd</c>, then kept or
        /// removed with <c>Remove</c>, <c>TryRemove(line)</c> or <c>TryRemove(value)</c>.
        /// </summary>
        private readonly struct GridEdit(LineSegment line, bool useTryAdd, int removeKind)
        {
            public readonly LineSegment Line = line;
            public readonly bool UseTryAdd = useTryAdd;

            /// <summary>0 keeps the line; 1 <c>Remove</c>, 2 <c>TryRemove(line)</c>, 3 <c>TryRemove(value)</c>.</summary>
            public readonly int RemoveKind = removeKind;
        }

        /// <summary>
        /// Lines with distinct bounding boxes: the search enumerators drop repeats with <see cref="LineSegment.Compare"/>,
        /// which orders by bounding box, so two lines sharing one would come back as one.
        /// </summary>
        private static Gen<(int EstimatedLineCount, GridEdit[] Edits)> GridEdits =>
            from estimated in Gen.Choose(0, 400)
            from n in Gen.Choose(1, 60)
            from lines in Gen.ArrayOf(n, VolumeLine)
            from useTryAdd in Gen.ArrayOf(n, Arb.Generate<bool>())
            from removeKind in Gen.ArrayOf(n, Gen.Choose(0, 3))
            select (estimated, lines.GroupBy(l => (l.MinX, l.MinY, l.MaxX, l.MaxY))
                                    .Select((g, i) => new GridEdit(g.First(), useTryAdd[i], removeKind[i]))
                                    .ToArray());

        /// <summary>
        /// A short piece of <paramref name="line"/> starting at <paramref name="end"/>. Its search cells include the
        /// cell holding <paramref name="end"/>, which every line is filed under, so a grid that filed the line in
        /// all of its cells returns the line for both ends.
        /// </summary>
        private static LineSegment StubAt(in LineSegment line, in Vector2 end)
        {
            Vector2 other = end == line.A ? line.B : line.A;
            return new LineSegment(end, end + ((other - end) * 0.01));
        }

        /// <summary>
        /// The widest cell <see cref="GridEdits"/> can produce: an estimate of 2 or 3 lines gives a 2 x 2 grid over
        /// <see cref="VolumeBounds"/>.
        /// </summary>
        private const double WidestCell = 50_000;

        /// <summary>
        /// True when <paramref name="point"/> may lie in cell (0, 0). <c>UniqueItems</c> compares the first sorted item
        /// with <c>default</c>, so <c>GetCoordsForLine</c> drops that cell for diagonal lines, both when filing a line and
        /// when searching; a line is then not found from an end in that cell.
        /// </summary>
        private static bool MayBeInBottomLeftCell(in Vector2 point) => point.X < WidestCell && point.Y < WidestCell;

        /// <summary>
        /// After any mix of adds and removes, the grid holds exactly the lines that were not removed: the counts and
        /// lookups agree, a search over the whole bounds meets no removed line in any cell (a leftover would throw
        /// from the value lookup or add a value), and each kept line is found from both of its ends (except an end that
        /// may be in cell (0, 0); see <see cref="MayBeInBottomLeftCell"/>).
        /// </summary>
        [TestMethod]
        public void LineSearchGrid_FsCheck_AddThenRemove_KeepsCellsAndTablesInStep()
        {
            Prop.ForAll(Arb.From(GridEdits), input =>
            {
                LineSearchGrid<int> grid = new(VolumeBounds, input.EstimatedLineCount);
                GridEdit[] edits = input.Edits;

                for (int i = 0; i < edits.Length; i++)
                {
                    if (edits[i].UseTryAdd)
                        Assert.IsTrue(grid.TryAdd(edits[i].Line, i), $"TryAdd {i}");
                    else
                        grid.Add(edits[i].Line, i);
                }

                for (int i = 0; i < edits.Length; i++)
                {
                    LineSegment line = edits[i].Line;
                    switch (edits[i].RemoveKind)
                    {
                        case 1:
                            grid.Remove(line);
                            break;
                        case 2:
                            Assert.IsTrue(grid.TryRemove(line, out int removedValue), $"TryRemove(line) {i}");
                            Assert.AreEqual(i, removedValue);
                            break;
                        case 3:
                            Assert.IsTrue(grid.TryRemove(i, out LineSegment removedLine), $"TryRemove(value) {i}");
                            Assert.AreEqual(line, removedLine);
                            break;
                    }
                }

                int[] kept = Enumerable.Range(0, edits.Length).Where(i => edits[i].RemoveKind == 0).ToArray();

                Assert.AreEqual(kept.Length, grid.Count, "Count");
                for (int i = 0; i < edits.Length; i++)
                {
                    bool isKept = edits[i].RemoveKind == 0;
                    Assert.AreEqual(isKept, grid.Contains(edits[i].Line), $"Contains(line) {i}");
                    Assert.AreEqual(isKept, grid.Contains(i), $"Contains(value) {i}");
                }

                CollectionAssert.AreEquivalent(kept, grid.GetValues(VolumeBounds), "values in every cell");

                foreach (int i in kept)
                {
                    LineSegment line = edits[i].Line;
                    foreach (Vector2 end in new[] { line.A, line.B })
                    {
                        if (MayBeInBottomLeftCell(end))
                            continue;

                        CollectionAssert.Contains(grid.GetPotentialIntersections(StubAt(line, end)).ToArray(), line, $"line {i} from {end}");
                    }
                }

                return true;
            }).QuickCheckThrowOnFailure();
        }

        [TestMethod]
        public void LineSearchGrid_TryAdd_DuplicateValueOrLine_ReturnsFalseAndLeavesGridUnchanged()
        {
            LineSearchGrid<int> grid = new(VolumeBounds, 100);
            LineSegment diagonal = new(new Vector2(100, 200), new Vector2(90_000, 80_000));
            LineSegment other = new(new Vector2(5_000, 5_000), new Vector2(5_000, 60_000));

            Assert.IsTrue(grid.TryAdd(diagonal, 1));
            Assert.IsFalse(grid.TryAdd(other, 1), "duplicate value");
            Assert.IsFalse(grid.TryAdd(diagonal, 2), "duplicate line");

            Assert.AreEqual(1, grid.Count);
            Assert.IsFalse(grid.Contains(other));
            Assert.IsFalse(grid.Contains(2));
            CollectionAssert.AreEquivalent(new[] { 1 }, grid.GetValues(VolumeBounds));

            Assert.IsTrue(grid.TryRemove(diagonal, out int removed));
            Assert.AreEqual(1, removed);
            CollectionAssert.AreEquivalent(new int[0], grid.GetValues(VolumeBounds));
        }

        [TestMethod]
        public void LineSearchGrid_TryRemove_Missing_ReturnsFalse()
        {
            LineSearchGrid<int> grid = new(VolumeBounds, 100);
            LineSegment line = new(new Vector2(100, 200), new Vector2(90_000, 80_000));
            grid.Add(line, 7);

            Assert.IsFalse(grid.TryRemove(new LineSegment(new Vector2(1, 1), new Vector2(2, 2)), out int value));
            Assert.AreEqual(default, value);
            Assert.IsFalse(grid.TryRemove(8, out LineSegment oldLine));
            Assert.AreEqual(new LineSegment(), oldLine);
            Assert.AreEqual(1, grid.Count);
            CollectionAssert.AreEquivalent(new[] { 7 }, grid.GetValues(VolumeBounds));
        }

        /// <summary>
        /// <c>Remove</c> of a line the grid does not hold throws before it touches a cell. The second missing line is
        /// the case where touching the cells first would do damage: it equals the filed line within
        /// <see cref="Tolerance.Epsilon"/>, so a cell's <c>List.Remove</c> would give up the filed line for it, but it
        /// hashes apart, so the lookup table does not know it.
        /// </summary>
        [TestMethod]
        public void LineSearchGrid_Remove_Missing_ThrowsBeforeAnyCellChanges()
        {
            LineSearchGrid<int> grid = new(VolumeBounds, 100);
            LineSegment filed = new(new Vector2(100.0004, 200), new Vector2(90_000, 80_000));
            grid.Add(filed, 7);

            LineSegment elsewhere = new(new Vector2(500, 900), new Vector2(70_000, 20_000));
            LineSegment nearEqual = new(new Vector2(100.0006, 200), new Vector2(90_000, 80_000));
            Assert.IsTrue(filed.Equals(nearEqual), "premise: equal within the tolerance");
            Assert.AreNotEqual(filed.GetHashCode(), nearEqual.GetHashCode(), "premise: hashed apart");

            foreach (LineSegment missing in new[] { elsewhere, nearEqual })
            {
                Assert.ThrowsExactly<KeyNotFoundException>(() => grid.Remove(missing), $"Remove {missing}");
                Assert.IsFalse(grid.TryRemove(missing, out int _), $"TryRemove {missing}");

                Assert.AreEqual(1, grid.Count);
                Assert.IsTrue(grid.Contains(filed));
                CollectionAssert.AreEquivalent(new[] { 7 }, grid.GetValues(VolumeBounds), $"cells after {missing}");
            }

            grid.Remove(filed);
            Assert.AreEqual(0, grid.Count);
            CollectionAssert.AreEquivalent(new int[0], grid.GetValues(VolumeBounds));
        }
    }
}
