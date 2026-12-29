using System.Collections.Generic;
using System.Linq;
using System.Net.Mime;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viking.Identity.Data;
using Viking.Identity.Models;

namespace Viking.Identity.Server.WebApi.ApiControllers
{
    /// <summary>One account in the answer of GET /api/review-people.</summary>
    public class ReviewPerson
    {
        /// <summary>The Identity subject id.</summary>
        [JsonPropertyName("sub")]
        public string Sub { get; set; }

        /// <summary>The login name.</summary>
        [JsonPropertyName("username")]
        public string Username { get; set; }

        /// <summary>Given and family name, or the login name when both are empty.</summary>
        [JsonPropertyName("name")]
        public string Name { get; set; }
    }

    /// <summary>Answer of GET /api/review-people.</summary>
    public class ReviewPeopleResponse
    {
        [JsonPropertyName("people")]
        public IReadOnlyList<ReviewPerson> People { get; set; }
    }

    /// <summary>
    /// The people a review-site question can be assigned to: accounts that can sign in, in the people order of the
    /// management site (family, given, user name). Account names only, no email or other claims. The site calls it with
    /// its own client-credentials token (client review-kit, scope review.scope).
    /// </summary>
    [ApiController]
    [Route("api/review-people")]
    [Produces(MediaTypeNames.Application.Json)]
    [Authorize(Policy = Program.ReviewScopePolicy)]
    public class ReviewPeopleController : ControllerBase
    {
        private readonly ApplicationDbContext _context;

        public ReviewPeopleController(ApplicationDbContext context)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<ActionResult<ReviewPeopleResponse>> Get()
        {
            var users = await _context.ReviewPeopleAsync();
            return new ReviewPeopleResponse { People = users.Select(ToPerson).ToList() };
        }

        internal static ReviewPerson ToPerson(ApplicationUser u)
        {
            var name = string.Join(" ", new[] { u.GivenName, u.FamilyName }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()));
            return new ReviewPerson { Sub = u.Id, Username = u.UserName, Name = name.Length > 0 ? name : u.UserName };
        }
    }
}
