using System.Linq;
using Microsoft.EntityFrameworkCore;

namespace Viking.DataModel.Annotation
{
    public partial class AnnotationContext
    {
        /// <summary>
        /// Locations whose own structure has at least <paramref name="minLocations"/> rows.
        /// Lossy prefilter for residual-field admission; does not encode Catmull-Rom.
        /// The caller chooses the minimum; its default is <c>AnnotationVizLib.JointRegistrationOptions.MinStructureLocations</c>.
        /// </summary>
        public IQueryable<Location> ResidualFieldCandidateLocations(int minLocations)
        {
            if (minLocations < 1)
                throw new System.ArgumentOutOfRangeException(nameof(minLocations), minLocations, "At least one location.");
            return Locations.FromSqlInterpolated($"SELECT * FROM dbo.ResidualFieldCandidateLocations({minLocations})");
        }
    }
}
