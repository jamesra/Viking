using System.Collections.Generic;
using System.Data;
using System.Data.Entity.Core.Objects;
using System.Data.Entity.Infrastructure;
using System.Linq;

namespace ConnectomeDataModel
{
    public partial class ConnectomeEntities
    {
        /// <param name="minLocations">At least 1; the caller's default is <c>AnnotationVizLib.JointRegistrationOptions.MinStructureLocations</c>.</param>
        public IQueryable<Location> SelectResidualFieldCandidateLocations(int minLocations)
        {
            if (minLocations < 1)
                throw new System.ArgumentOutOfRangeException(nameof(minLocations), minLocations, "At least one location.");
            int min = minLocations;
            if (Database.Connection.State != ConnectionState.Open)
                Database.Connection.Open();

            Location[] rows;
            using (var cmd = Database.Connection.CreateCommand())
            {
                cmd.CommandText = "SELECT * FROM dbo.ResidualFieldCandidateLocations(@MinLocations)";
                var parameter = cmd.CreateParameter();
                parameter.ParameterName = "@MinLocations";
                parameter.Value = min;
                cmd.Parameters.Add(parameter);
                using var reader = cmd.ExecuteReader();
                rows = [.. ((IObjectContextAdapter)this).ObjectContext.Translate<Location>(reader, "Locations", MergeOption.NoTracking)];
            }

            Database.Connection.Close();
            return rows.AsQueryable();
        }
    }
}
