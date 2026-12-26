using System.Collections.Generic;
using System.Net.Mime;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viking.Identity.Data;

namespace Viking.Identity.Server.WebApi.ApiControllers
{
    /// <summary>Answer of GET /api/review-scope.</summary>
    public class ReviewScopeResponse
    {
        /// <summary>True for a member of the site-defined Domain Experts group.</summary>
        [JsonPropertyName("site_wide")]
        public bool SiteWide { get; set; }

        /// <summary>Names of the annotation contexts (volumes) the person is a Domain Expert for.</summary>
        [JsonPropertyName("volumes")]
        public IReadOnlyList<string> Volumes { get; set; }
    }

    /// <summary>
    /// Which volumes a person may answer questions about on the review site. The site calls it with its own
    /// client-credentials token (client review-kit, scope review.scope).
    /// </summary>
    [ApiController]
    [Route("api/review-scope")]
    [Produces(MediaTypeNames.Application.Json)]
    [Authorize(Policy = Program.ReviewScopePolicy)]
    public class ReviewScopeController : ControllerBase
    {
        private readonly ApplicationDbContext _context;

        public ReviewScopeController(ApplicationDbContext context)
        {
            _context = context;
        }

        /// <param name="sub">The person's Identity subject id. An unknown id gets no volumes.</param>
        [HttpGet]
        public async Task<ActionResult<ReviewScopeResponse>> Get([FromQuery] string sub)
        {
            if (string.IsNullOrWhiteSpace(sub))
                return BadRequest(new { error = "sub is required." });

            var (siteWide, volumes) = await _context.DomainExpertVolumesAsync(sub);
            return new ReviewScopeResponse { SiteWide = siteWide, Volumes = volumes };
        }
    }
}
