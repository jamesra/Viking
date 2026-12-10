using System;
using System.Net.Mime;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Viking.Identity.Server.Extensions.Services;

namespace Viking.Identity.Server.WebApi.ApiControllers
{
    /// <summary>Body of POST /api/volumes.</summary>
    public class VolumeRegistrationRequest
    {
        public long OrganizationalUnitId { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string VikingXmlUrl { get; set; }

        /// <summary>Slack user id of the person who approved the registration; required, logged with the client id.</summary>
        public string ApprovedBySlackUserId { get; set; }
    }

    /// <summary>Body of the POST and GET /api/volumes answers.</summary>
    public class VolumeRegistrationResponse
    {
        /// <summary>The image set id; null for a volume whose VikingXML was never read.</summary>
        public long? VolumeId { get; set; }
        public long? AnnotationContextId { get; set; }
        public bool Created { get; set; }
    }

    /// <summary>
    /// Volume registration for the NAS capture watcher: idempotent on the VikingXML URL, limited to the organizational
    /// units in <c>VolumeRegistration:AllowedOrganizationalUnitIds</c> and those the API created. Requires scope
    /// identity.volumes.create.
    /// </summary>
    [ApiController]
    [Route("api/volumes")]
    [Produces(MediaTypeNames.Application.Json)]
    [Authorize(Policy = Program.VolumeRegistrationPolicy)]
    public class VolumesController : ControllerBase
    {
        private readonly VolumeRegistrationService _registration;

        public VolumesController(VolumeRegistrationService registration)
        {
            _registration = registration;
        }

        /// <summary>
        /// Registers a volume: 201 when created (only after its VikingXML was read), 200 when the URL is already
        /// registered under that unit, 409 when it is registered under another unit or the name is taken, 403 for a
        /// unit that does not accept registration, 422 when the VikingXML cannot be read (nothing is created).
        /// </summary>
        [HttpPost]
        [ProducesResponseType(typeof(VolumeRegistrationResponse), StatusCodes.Status201Created)]
        [ProducesResponseType(typeof(VolumeRegistrationResponse), StatusCodes.Status200OK)]
        public async Task<IActionResult> Register([FromBody] VolumeRegistrationRequest request)
        {
            if (request == null)
                return BadRequest(new { error = "A request body is required." });

            Uri.TryCreate(request.VikingXmlUrl?.Trim(), UriKind.Absolute, out var url);
            var result = await _registration.RegisterAsync(
                request.OrganizationalUnitId, request.Name, request.Description, url,
                request.ApprovedBySlackUserId?.Trim(), OAuthTokenClient.GetClientId(User), HttpContext.RequestAborted);

            return result.Status switch
            {
                VolumeRegistrationStatus.Created => Created(LocationOf(url), ToResponse(result)),
                VolumeRegistrationStatus.Existing => Ok(ToResponse(result)),
                VolumeRegistrationStatus.UnitNotAllowed => StatusCode(StatusCodes.Status403Forbidden, new { error = result.Error }),
                VolumeRegistrationStatus.UrlRegisteredElsewhere => Conflict(new { error = result.Error }),
                VolumeRegistrationStatus.NameTaken => Conflict(new { error = result.Error }),
                VolumeRegistrationStatus.VikingXmlUnavailable => UnprocessableEntity(new { error = result.Error }),
                _ => BadRequest(new { error = result.Error })
            };
        }

        /// <summary>The volume registered for <paramref name="vikingXmlUrl"/> in an allowed unit, or 404.</summary>
        [HttpGet]
        [ProducesResponseType(typeof(VolumeRegistrationResponse), StatusCodes.Status200OK)]
        public async Task<IActionResult> Find([FromQuery] string vikingXmlUrl)
        {
            if (!Uri.TryCreate(vikingXmlUrl?.Trim(), UriKind.Absolute, out var url))
                return BadRequest(new { error = "vikingXmlUrl must be an absolute http or https URL." });

            var result = await _registration.FindAsync(url, HttpContext.RequestAborted);
            return result == null ? NotFound() : Ok(ToResponse(result));
        }

        private string LocationOf(Uri url) =>
            $"{Request.PathBase}/api/volumes?vikingXmlUrl={Uri.EscapeDataString(url.AbsoluteUri)}";

        private static VolumeRegistrationResponse ToResponse(VolumeRegistrationResult result) => new VolumeRegistrationResponse
        {
            VolumeId = result.VolumeId,
            AnnotationContextId = result.AnnotationContextId,
            Created = result.Created
        };
    }
}
