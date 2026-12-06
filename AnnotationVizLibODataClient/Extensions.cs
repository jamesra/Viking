using ODataClient.ConnectomeDataModel;
using Microsoft.OData.Client;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;

namespace AnnotationVizLib.OData
{

    public static class ODataExtensions
    {
        public static UnitsAndScale.Scale ToGeometryScale(this ODataClient.ConnectomeDataModel.Scale scale)
        {
            return new UnitsAndScale.Scale(new UnitsAndScale.AxisUnits(scale.X.Value, scale.X.Units),
                                      new UnitsAndScale.AxisUnits(scale.Y.Value, scale.Y.Units),
                                      new UnitsAndScale.AxisUnits(scale.Z.Value, scale.Z.Units));
        }




        /// <summary>
        /// Runs <paramref name="query"/> asynchronously and returns every entity, following the nextLink until the
        /// service stops issuing one.
        /// </summary>
        /// <remarks>
        /// Executing a <see cref="DataServiceQuery{T}"/> returns only the first page and drops the nextLink silently;
        /// StructureLinks pages at 16,384 and RC1 has about 33,000 links, so a whole-volume motif export lost about
        /// half its connections without an error. The OData client checks the token only before it sends, so
        /// <c>WaitAsync</c> stops the wait on a request that never answers; the abandoned request holds no thread and
        /// ends at the HTTP client's own timeout.
        /// </remarks>
        /// <typeparam name="T">The type of entities in the result set</typeparam>
        /// <param name="query">The query to run; its <see cref="DataServiceQuery.Context"/> requests the later pages.</param>
        /// <param name="cancellationToken">Stops the wait for the current page and the requests for later ones.</param>
        /// <returns>Every entity of every page, in the service's order.</returns>
        public static async Task<List<T>> GetAllPagesToListAsync<T>(
            this DataServiceQuery<T> query,
            CancellationToken cancellationToken = default)
        {
            List<T> all = [];
            var response = (QueryOperationResponse<T>)await query.ExecuteAsync(cancellationToken).WaitAsync(cancellationToken);
            while (true)
            {
                all.AddRange(response);
                DataServiceQueryContinuation<T> next = response.GetContinuation();
                if (next is null)
                    return all;
                response = (QueryOperationResponse<T>)await query.Context.ExecuteAsync(next, cancellationToken).WaitAsync(cancellationToken);
            }
        }

    }
}
