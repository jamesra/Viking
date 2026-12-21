using System.Linq;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viking.Identity.Data;

namespace Viking.Identity.Server.WebManagement.Controllers
{
    /// <summary>
    /// Only the remote name check of the Create forms (<see cref="Models.UserViewModels.CreateResourceViewModel"/>).
    /// Each type has its own pages; the search box finds any of them.
    /// </summary>
    [Authorize]
    public class ResourcesController : Controller
    {
        private readonly ApplicationDbContext _context;

        public ResourcesController(ApplicationDbContext context)
        {
            _context = context;
        }

        public IActionResult VerifyUniqueName(string Name, long? Id, string ResourceTypeId = null)
        {
            if (_context.IsResourceNameTaken(Name, ResourceTypeId, Id))
            {
                var typeLabel = string.IsNullOrWhiteSpace(ResourceTypeId) ? "resource" : ResourceTypeId.ToLowerInvariant();
                return Json($"A {typeLabel} named {Name} already exists");
            }

            // When ResourceTypeId is omitted (legacy callers), fall back to global name check.
            if (string.IsNullOrWhiteSpace(ResourceTypeId))
            {
                var query = _context.Resource.AsQueryable();
                if (Id.HasValue)
                {
                    query = query.Where(r => r.Id != Id.Value);
                }

                if (query.Any(r => r.Name == Name))
                {
                    return Json($"A resource named {Name} already exists");
                }
            }

            return Json(true);
        }
    }
}
