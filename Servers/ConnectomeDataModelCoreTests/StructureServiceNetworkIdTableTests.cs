using gRPCAnnotationService;
using System.Data;
using System.Linq;
using Xunit;

namespace ConnectomeDataModelCoreTests
{
    /// <summary>
    /// Pins the table valued parameter that <see cref="StructureService.GetNetworkedStructures"/>,
    /// <see cref="StructureService.GetChildStructuresInNetwork"/> and
    /// <see cref="StructureService.GetStructureLinksInNetwork"/> send to the network procedures. The parameter's type,
    /// [dbo].[integer_list], has a PRIMARY KEY on ID, so SQL Server fails the whole call with error 2627 when an id
    /// appears twice (checked against the throwaway AnnotationTest database: <c>INSERT @i VALUES (1),(1)</c>). The
    /// request's ids are a set, so a repeated id must reach the procedure once. The three RPCs build the table only
    /// through <see cref="StructureService.IdTable"/>; the stored procedures run on a second context that shares the
    /// connection but not the test interceptors, so the table is checked where it is built.
    /// </summary>
    public class StructureServiceNetworkIdTableTests
    {
        [Fact]
        public void RepeatedIdsAppearOnce()
        {
            var table = StructureService.IdTable(new long[] { 5, 3, 5, 5, 3 });

            Assert.Equal(new[] { 3L, 5L }, Ids(table));
        }

        [Fact]
        public void DistinctIdsAreAllKept()
        {
            Assert.Equal(new[] { -4L, 0L, 9L }, Ids(StructureService.IdTable(new long[] { 9, 0, -4 })));
        }

        [Fact]
        public void NoIdsGiveAnEmptyTableWithTheIdColumn()
        {
            var table = StructureService.IdTable(new long[0]);

            Assert.Empty(table.Rows);
            Assert.Equal(typeof(long), table.Columns["ID"].DataType);
        }

        private static long[] Ids(DataTable table) =>
            table.Rows.Cast<DataRow>().Select(r => (long)r["ID"]).OrderBy(id => id).ToArray();
    }
}
