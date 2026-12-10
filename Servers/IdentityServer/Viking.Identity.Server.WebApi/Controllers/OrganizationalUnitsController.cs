using System.Collections.Generic;
using System.Linq;
using System.Net.Mime;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Viking.Identity.Server.Extensions.Services;

namespace Viking.Identity.Server.WebApi.ApiControllers
{
    public class OrganizationalUnitVolumeDto
    {
        public long VolumeId { get; set; }
        public string Name { get; set; }
        public string VikingXmlUrl { get; set; }
    }

    public class OrganizationalUnitDto
    {
        public long OrganizationalUnitId { get; set; }
        public string Name { get; set; }
        public bool Allowed { get; set; }
        public List<OrganizationalUnitVolumeDto> Volumes { get; set; }
    }

    /// <summary>Body of POST /api/organizationalUnits.</summary>
    public class OrganizationalUnitRequest
    {
        public string Name { get; set; }

        /// <summary>Email of a registered user, who becomes the unit's administrator.</summary>
        public string OwnerEmail { get; set; }

        /// <summary>Slack user id of the person who approved the unit; required, logged with the client id.</summary>
        public string ApprovedBySlackUserId { get; set; }
    }

    public class OrganizationalUnitResponse
    {
        public long OrganizationalUnitId { get; set; }
        public bool Created { get; set; }

        /// <summary>"granted": the owner administers the unit.</summary>
        public string Owner { get; set; }
    }

    /// <summary>
    /// Organizational units for the NAS capture watcher: the list (scope identity.volumes.create) and lab unit
    /// creation (scope identity.organizations.create).
    /// </summary>
    [ApiController]
    [Route("api/organizationalUnits")]
    [Produces(MediaTypeNames.Application.Json)]
    public class OrganizationalUnitsController : ControllerBase
    {
        private readonly VolumeRegistrationService _registration;

        public OrganizationalUnitsController(VolumeRegistrationService registration)
        {
            _registration = registration;
        }

        /// <summary>
        /// Every unit, whether it accepts volume registration, and the volumes of those that do. Read-only.
        /// </summary>
        [HttpGet]
        [Authorize(Policy = Program.VolumeRegistrationPolicy)]
        public async Task<ActionResult<List<OrganizationalUnitDto>>> List()
        {
            var units = await _registration.ListOrganizationalUnitsAsync(HttpContext.RequestAborted);
            return units.Select(u => new OrganizationalUnitDto
            {
                OrganizationalUnitId = u.OrganizationalUnitId,
                Name = u.Name,
                Allowed = u.Allowed,
                Volumes = u.Volumes.Select(v => new OrganizationalUnitVolumeDto
                {
                    VolumeId = v.VolumeId,
                    Name = v.Name,
                    VikingXmlUrl = v.VikingXmlUrl?.AbsoluteUri
                }).ToList()
            }).ToList();
        }

        /// <summary>
        /// Creates a lab unit owned by a registered user: 201 when created, 200 when a unit with exactly this name
        /// that this client may manage exists (the owner's grant is restored if missing), 409 when the name belongs
        /// to another unit, 422 {"error":"unknown_owner"} when no user has the owner's email (nothing is created).
        /// </summary>
        [HttpPost]
        [Authorize(Policy = Program.OrganizationCreatePolicy)]
        [ProducesResponseType(typeof(OrganizationalUnitResponse), StatusCodes.Status201Created)]
        [ProducesResponseType(typeof(OrganizationalUnitResponse), StatusCodes.Status200OK)]
        public async Task<IActionResult> Create([FromBody] OrganizationalUnitRequest request)
        {
            if (request == null)
                return BadRequest(new { error = "A request body is required." });

            var result = await _registration.CreateOrganizationalUnitAsync(
                request.Name, request.OwnerEmail, request.ApprovedBySlackUserId?.Trim(),
                OAuthTokenClient.GetClientId(User), HttpContext.RequestAborted);

            var body = new OrganizationalUnitResponse
            {
                OrganizationalUnitId = result.OrganizationalUnitId ?? 0,
                Created = result.Created,
                Owner = result.Owner
            };

            return result.Status switch
            {
                VolumeRegistrationStatus.Created => StatusCode(StatusCodes.Status201Created, body),
                VolumeRegistrationStatus.Existing => Ok(body),
                VolumeRegistrationStatus.NameTaken => Conflict(new { error = result.Error }),
                VolumeRegistrationStatus.UnknownOwner => UnprocessableEntity(new { error = "unknown_owner" }),
                _ => BadRequest(new { error = result.Error })
            };
        }
    }
}
