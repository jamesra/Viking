using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Mime;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Viking.Identity.Server.Extensions.Services;
using Viking.Identity.Server.Services;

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

        /// <summary>
        /// Email of the unit's owner, who becomes its administrator; a person with no account is emailed an
        /// invitation to register.
        /// </summary>
        public string OwnerEmail { get; set; }

        /// <summary>Slack user id of the person who approved the unit; required, logged with the client id.</summary>
        public string ApprovedBySlackUserId { get; set; }
    }

    public class OrganizationalUnitResponse
    {
        public long OrganizationalUnitId { get; set; }
        public bool Created { get; set; }

        /// <summary>"granted": the owner administers the unit. "invited": the owner was emailed an invitation to register.</summary>
        public string Owner { get; set; }

        /// <summary>When the open invitation expires; only with "invited".</summary>
        public DateTime? InviteExpiresUtc { get; set; }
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
        private readonly IEmailSender _emailSender;
        private readonly VikingIdentityServerOptions _identityOptions;

        public OrganizationalUnitsController(
            VolumeRegistrationService registration,
            IEmailSender emailSender,
            IOptions<VikingIdentityServerOptions> identityOptions)
        {
            _registration = registration;
            _emailSender = emailSender;
            _identityOptions = identityOptions.Value;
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
        /// Creates a lab unit: 201 when created, 200 when a unit with exactly this name that this client may manage
        /// exists (the owner's grant is restored if missing), 409 when the name belongs to another unit. An owner with
        /// no account is emailed an invitation to register ("owner": "invited"; the link is never returned). 422
        /// {"error":"invalid_owner_email"} for an email that is not an address; 502 {"error":"invite_email_failed"}
        /// when the invitation could not be sent (nothing is created; the same request may be repeated).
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
                OAuthTokenClient.GetClientId(User), SendInviteAsync, HttpContext.RequestAborted);

            var body = new OrganizationalUnitResponse
            {
                OrganizationalUnitId = result.OrganizationalUnitId ?? 0,
                Created = result.Created,
                Owner = result.Owner,
                InviteExpiresUtc = result.InviteExpiresUtc
            };

            return result.Status switch
            {
                VolumeRegistrationStatus.Created => StatusCode(StatusCodes.Status201Created, body),
                VolumeRegistrationStatus.Existing => Ok(body),
                VolumeRegistrationStatus.NameTaken => Conflict(new { error = result.Error }),
                VolumeRegistrationStatus.InvalidOwnerEmail => UnprocessableEntity(new { error = "invalid_owner_email" }),
                VolumeRegistrationStatus.InviteEmailFailed => StatusCode(StatusCodes.Status502BadGateway, new { error = "invite_email_failed" }),
                _ => BadRequest(new { error = result.Error })
            };
        }

        /// <summary>Emails the owner the management site's registration link for the invite.</summary>
        private Task SendInviteAsync(string email, string unitName, string inviteToken)
        {
            var link = $"{_identityOptions.GetManagementPublicBaseUrl()}Account/Register?invite={Uri.EscapeDataString(inviteToken)}";
            return _emailSender.SendLabOwnerInviteAsync(email, unitName, link);
        }
    }
}
