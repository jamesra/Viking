using ConnectomeDataModel;
using Microsoft.AspNet.OData;
using Microsoft.AspNet.OData.Extensions;
using Microsoft.AspNet.OData.Routing;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Web.Http;

namespace ConnectomeODataV4.Controllers
{
    /*
    The WebApiConfig class may require additional changes to add a route for this controller. Merge these statements into the Register method of the WebApiConfig class as applicable. Note that OData URLs are case sensitive.

    using System.Web.Http.OData.Builder;
    using System.Web.Http.OData.Extensions;
    using ConnectomeODataV4.Models;
    ODataConventionModelBuilder builder = new ODataConventionModelBuilder();
    builder.EntitySet<Structure>("Structures");
    builder.EntitySet<Location>("Locations"); 
    builder.EntitySet<StructureType>("StructureTypes"); 
    builder.EntitySet<StructureLink>("StructureLinks"); 
    config.Routes.MapODataServiceRoute("odata", "odata", builder.GetEdmModel());
    */
    /// <summary>
    /// Constructor with dependency injection
    /// </summary>
    public class StructuresController(ConnectomeEntities db, ILogger<StructuresController> logger) : ODataController
    {
        private readonly ConnectomeEntities _db = db ?? throw new ArgumentNullException(nameof(db));
        private readonly ILogger<StructuresController> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        // GET: odata/Structures
        [EnableQuery(PageSize = 2048)]
        public IQueryable<Structure> GetStructures()
        {
            try
            {
                _logger.LogInformation("Fetching structures");
                _db.ConfigureAsReadOnly();
                return _db.Structures;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching structures");
                throw;
            }
        }

        // GET: odata/Structures(5)
        [EnableQuery]
        public SingleResult<Structure> GetStructure([FromODataUri] long key)
        {
            try
            {
                _logger.LogInformation("Fetching structure with ID {StructureId}", key);
                _db.ConfigureAsReadOnly();
                return SingleResult.Create(_db.Structures.Where(structure => structure.ID == key));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching structure with ID {StructureId}", key);
                throw;
            }
        }

        /// <summary>
        /// Return the ODataPath we need to set on requests when invoking functions that return collections of entities
        /// </summary>
        /// <returns></returns>
        private ODataPath GetRequestPath()
        {
            /*return new DefaultODataPathHandler().Parse(System.Web.HttpContext.Current.Request.Url.GetLeftPart(System.UriPartial.Path),
                                                                 "Structures",
                                                                 Request.ODataProperties().Path);*/
            return new DefaultODataPathHandler().Parse(System.Web.HttpContext.Current.Request.Url.GetLeftPart(System.UriPartial.Path),
                                                                 "Structures",
                                                                 Request.GetRequestContainer());
        }

        /*
        // PUT: odata/Structures(5)
        public async Task<IHttpActionResult> Put([FromODataUri] long key, Delta<Structure> patch)
        {
            Validate(patch.GetEntity());

            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            Structure structure = await db.Structures.FindAsync(key);
            if (structure is null)
            {
                return NotFound();
            }

            patch.Put(structure);

            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!StructureExists(key))
                {
                    return NotFound();
                }
                else
                {
                    throw;
                }
            }

            return Updated(structure);
        }

        // POST: odata/Structures
        public async Task<IHttpActionResult> Post(Structure structure)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            db.Structures.Add(structure);
            await db.SaveChangesAsync();

            return Created(structure);
        }

        // PATCH: odata/Structures(5)
        [AcceptVerbs("PATCH", "MERGE")]
        public async Task<IHttpActionResult> Patch([FromODataUri] long key, Delta<Structure> patch)
        {
            Validate(patch.GetEntity());

            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            Structure structure = await db.Structures.FindAsync(key);
            if (structure is null)
            {
                return NotFound();
            }

            patch.Patch(structure);

            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!StructureExists(key))
                {
                    return NotFound();
                }
                else
                {
                    throw;
                }
            }

            return Updated(structure);
        }

        // DELETE: odata/Structures(5)
        public async Task<IHttpActionResult> Delete([FromODataUri] long key)
        {
            Structure structure = await db.Structures.FindAsync(key);
            if (structure is null)
            {
                return NotFound();
            }

            db.Structures.Remove(structure);
            await db.SaveChangesAsync();

            return StatusCode(HttpStatusCode.NoContent);
        }
        */

        // GET: odata/Structures(5)/Locations
        [HttpGet]
        [EnableQuery]
        public IQueryable<Location> GetLocations([FromODataUri] long key)
        {
            _db.ConfigureAsReadOnly();
            return _db.Structures.Where(m => m.ID == key).SelectMany(m => m.Locations);
        }

        // GET: odata/Structures(5)/LocationLinks
        [EnableQuery]
        public IQueryable<LocationLink> GetLocationLinks([FromODataUri] long key)
        {
            _db.ConfigureAsReadOnly();
            return _db.StructureLocationLinks(key);
        }



        // GET: odata/Structures(5)/Children
        [EnableQuery]
        public IQueryable<Structure> GetChildren([FromODataUri] long key)
        {
            _db.ConfigureAsReadOnly();
            return _db.Structures.Where(m => m.ID == key).SelectMany(m => m.Children);
        }

        // GET: odata/Structures(5)/Parent
        [EnableQuery]
        public SingleResult<Structure> GetParent([FromODataUri] long key)
        {
            _db.ConfigureAsReadOnly();
            return SingleResult.Create(_db.Structures.Where(m => m.ID == key).Select(m => m.Parent));
        }

        // GET: odata/Structures(5)/Type
        [EnableQuery]
        public SingleResult<StructureType> GetType([FromODataUri] long key)
        {
            _db.ConfigureAsReadOnly();
            return SingleResult.Create(_db.Structures.Where(m => m.ID == key).Select(m => m.Type));
        }

        // GET: odata/Structures(5)/SourceOfLinks
        [EnableQuery]
        public IQueryable<StructureLink> GetSourceOfLinks([FromODataUri] long key)
        {
            _db.ConfigureAsReadOnly();
            return _db.Structures.Where(m => m.ID == key).SelectMany(m => m.SourceOfLinks);
        }

        // GET: odata/Structures(5)/TargetOfLinks
        [EnableQuery]
        public IQueryable<StructureLink> GetTargetOfLinks([FromODataUri] long key)
        {
            _db.ConfigureAsReadOnly();
            return _db.Structures.Where(m => m.ID == key).SelectMany(m => m.TargetOfLinks);
        }

        [HttpGet]
        [ODataRoute("Scale()")]
        public IHttpActionResult GetScale()
        {
            UnitsAndScale.Scale scale = VikingWebAppSettings.AppSettings.GetScale();
            return Ok(ConnectomeODataV4.Scale.From(scale));
        }

        // GET: odata/StructureLocationLinks
        [HttpGet]
        [EnableQuery]
        [ODataRoute("StructureLocationLinks(StructureID={key})")]
        public IQueryable<LocationLink> StructureLocationLinks([FromODataUri] long key)
        {
            _db.ConfigureAsReadOnly();
            return _db.StructureLocationLinks(key);
        }

        /*
        [HttpGet]
        [EnableQuery]
        [ODataRoute("LocationLinks")]
        public IQueryable<LocationLink> LocationLinks([FromODataUri] long key)
        {
            return StructureLocationLinks(key);
        }
        */


        [HttpGet]
        [EnableQuery()]
        [ODataRoute("Network(IDs={IDs},Hops={Hops})")]
        public IQueryable<Structure> GetNetwork([FromODataUri] ICollection<long> IDs, [FromODataUri] int Hops)
        {
            _db.ConfigureAsReadOnly();
            Request.ODataProperties().Path = GetRequestPath();
            return _db.SelectNetworkStructures(IDs, NetworkHops.Clamp(Hops));
        }

        /*
        [HttpGet]
        [EnableQuery()]
        [ODataRoute("NetworkCells(IDs={IDs},Hops={Hops})")]
        public IQueryable<Structure> GetNetworkCells([FromODataUri] ICollection<long> IDs, [FromODataUri] int Hops)
        {
            Request.ODataProperties().Path = GetRequestPath(); 
            return db.SelectNetworkStructures(IDs, Hops);
        }
        */

        /*
        [HttpGet]
        [EnableQuery(PageSize = 2048)]
        //[ODataRoute("Structures/Network(IDs={IDs},Hops={Hops})")]
        //[ODataRoute("Network(IDs={IDs},Hops={Hops})")]
        public IQueryable<Structure> Network([FromODataUri] long[] IDs, [FromODataUri] int Hops)
        {
            //db.ConfigureAsReadOnly();

            IQueryable<Structure> Structures = db.SelectNetworkStructures(IDs, Hops);

            // https://github.com/OData/WebApi/issues/255
            
            //ODataPath path = new DefaultODataPathHandler().Parse(System.Web.HttpContext.Current.Request.Url.GetLeftPart(System.UriPartial.Path), "Structures");

            //Request.ODataProperties().Path = path;

            return Structures;
        }
        */


        [HttpGet]
        [EnableQuery()]
        [ODataRoute("NetworkChildStructures(IDs={IDs},Hops={Hops})")]
        public IQueryable<Structure> GetNetworkChildren([FromODataUri] long[] IDs, [FromODataUri] int Hops)
        {
            _db.ConfigureAsReadOnly();
            Request.ODataProperties().Path = GetRequestPath();
            return _db.SelectNetworkChildStructures(IDs, NetworkHops.Clamp(Hops));

            // https://github.com/OData/WebApi/issues/255 

        }

        /// <summary>
        /// Batched freshness for mesh caches: max LastModified and location count over each
        /// structure and its descendants. GET StructureFreshness(IDs=[...]) or
        /// StructureFreshness(IDs=[...],Depth=n). Depth omitted = 1 (direct children),
        /// 0 = the structure only, -1 = unlimited.
        /// </summary>
        [HttpGet]
        [ODataRoute("StructureFreshness(IDs={IDs})")]
        [ODataRoute("StructureFreshness(IDs={IDs},Depth={Depth})")]
        public IHttpActionResult GetStructureFreshness([FromODataUri] ICollection<long> IDs, [FromODataUri] int Depth = 1)
        {
            try
            {
                _logger.LogInformation("StructureFreshness for {Count} ids, depth {Depth}", IDs?.Count ?? 0, Depth);
                _db.ConfigureAsReadOnly();
                return Ok(_db.SelectStructureFreshness(IDs, Depth));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in StructureFreshness");
                throw;
            }
        }

        /// <summary>
        /// POST twin of StructureFreshness for ID lists too long for a URL.
        /// Body: {"IDs":[1,2,3],"Depth":-1}. Depth omitted = 1, 0 = structure only, -1 = unlimited.
        /// Read-only despite being an OData action (functions cannot take a request body).
        /// </summary>
        [HttpPost]
        [ODataRoute("StructureFreshnessBatch")]
        public IHttpActionResult PostStructureFreshnessBatch(ODataActionParameters parameters)
        {
            if (parameters == null || !ModelState.IsValid)
                return BadRequest(ModelState);

            var ids = parameters["IDs"] as IEnumerable<long>;
            int depth = parameters.TryGetValue("Depth", out object d) && d is int i ? i : 1;

            _logger.LogInformation("StructureFreshnessBatch for {Count} ids, depth {Depth}", ids?.Count() ?? 0, depth);
            _db.ConfigureAsReadOnly();
            return Ok(_db.SelectStructureFreshness(ids, depth));
        }

        /// <summary>
        /// GET Structures/ConnectomeODataV4.DistinctLabels(): every distinct structure label. A function takes no request
        /// body, so it has no ODataActionParameters argument: one made GET answer 415 (no body media type to read it from).
        /// </summary>
        [HttpGet]
        [EnableQuery()]
        public IQueryable<string> DistinctLabels()
        {
            _db.ConfigureAsReadOnly();
            return _db.Structures.Select(s => s.Label).Distinct();
        }

        // No need for Dispose override - DI container handles disposal

        private bool StructureExists(long key) => _db.Structures.Count(e => e.ID == key) > 0;
    }
}
