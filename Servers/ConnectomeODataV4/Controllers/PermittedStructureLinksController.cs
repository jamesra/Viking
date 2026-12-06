using ConnectomeDataModel;
using Microsoft.AspNet.OData;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Web.Http;

namespace ConnectomeODataV4.Controllers
{
    /// <summary>
    /// Read-only OData entity set of the structure type pairs that may be linked
    /// (<c>PermittedStructureLinks</c>, keyed by <c>SourceTypeID</c> and <c>TargetTypeID</c>).
    /// </summary>
    /// <remarks>Rows are changed only through the gRPC annotation service; this set has no write verbs.</remarks>
    public class PermittedStructureLinksController(ConnectomeEntities db, ILogger<PermittedStructureLinksController> logger) : ODataController
    {
        private readonly ConnectomeEntities _db = db ?? throw new ArgumentNullException(nameof(db));
        private readonly ILogger<PermittedStructureLinksController> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        /// <summary>Every permitted link; query options are applied by <see cref="EnableQueryAttribute"/>.</summary>
        // GET: odata/PermittedStructureLinks
        [EnableQuery(PageSize = WebApiConfig.PageSize)]
        public IQueryable<PermittedStructureLink> GetPermittedStructureLinks()
        {
            _logger.LogInformation("Fetching permitted structure links");
            _db.ConfigureAsReadOnly();
            return _db.PermittedStructureLink;
        }

        /// <summary>The permitted link from one structure type to another, or 404 when the pair has none.</summary>
        /// <param name="keySourceTypeID">Source structure type ID (first key part).</param>
        /// <param name="keyTargetTypeID">Target structure type ID (second key part).</param>
        // GET: odata/PermittedStructureLinks(SourceTypeID=1,TargetTypeID=2)
        [EnableQuery]
        public SingleResult<PermittedStructureLink> GetPermittedStructureLink([FromODataUri] long keySourceTypeID, [FromODataUri] long keyTargetTypeID)
        {
            _db.ConfigureAsReadOnly();
            return SingleResult.Create(ByKey(keySourceTypeID, keyTargetTypeID));
        }

        /// <summary>The source structure type of one permitted link.</summary>
        // GET: odata/PermittedStructureLinks(SourceTypeID=1,TargetTypeID=2)/SourceType
        [EnableQuery]
        public SingleResult<StructureType> GetSourceType([FromODataUri] long keySourceTypeID, [FromODataUri] long keyTargetTypeID)
        {
            _db.ConfigureAsReadOnly();
            return SingleResult.Create(ByKey(keySourceTypeID, keyTargetTypeID).Select(link => link.SourceType));
        }

        /// <summary>The target structure type of one permitted link.</summary>
        // GET: odata/PermittedStructureLinks(SourceTypeID=1,TargetTypeID=2)/TargetType
        [EnableQuery]
        public SingleResult<StructureType> GetTargetType([FromODataUri] long keySourceTypeID, [FromODataUri] long keyTargetTypeID)
        {
            _db.ConfigureAsReadOnly();
            return SingleResult.Create(ByKey(keySourceTypeID, keyTargetTypeID).Select(link => link.TargetType));
        }

        private IQueryable<PermittedStructureLink> ByKey(long sourceTypeID, long targetTypeID) =>
            _db.PermittedStructureLink.Where(link => link.SourceTypeID == sourceTypeID && link.TargetTypeID == targetTypeID);
    }
}
