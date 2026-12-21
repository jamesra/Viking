using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Viking.Identity.Data;
using Viking.Identity.Models;
using Viking.Identity.Server.Authorization;
using Viking.Identity.Server.WebManagement.Helpers;
using Viking.Identity.Server.WebManagement.Models;
using Viking.Identity.Server.WebManagement.Models.UserViewModels;

namespace Viking.Identity.Server.WebManagement.Controllers
{
    /// <summary>
    /// The menu bar's search box: finds objects by name (case-insensitive, anywhere in the name) and opens their page.
    /// Each type is filtered exactly as its own list page filters it, so a name the user could not see on that list
    /// never appears here.
    /// </summary>
    [Authorize]
    public class SearchController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly IAuthorizationService _authorization;

        public SearchController(ApplicationDbContext context, IAuthorizationService authorization)
        {
            _context = context;
            _authorization = authorization;
        }

        // GET: Search?q=RC1
        public async Task<IActionResult> Index(string q)
        {
            var model = new SearchViewModel { Query = q?.Trim() };
            if (string.IsNullOrEmpty(model.Query))
            {
                return View(model);
            }

            var term = model.Query.ToLower();
            var user = HttpContext.User;

            // Users: the Users list is for site administrators only.
            if (user.IsInRole(Special.Roles.Admin))
            {
                var users = (await _context.ApplicationUser
                        .Where(u => u.UserName.ToLower().Contains(term)
                                    || u.GivenName.ToLower().Contains(term)
                                    || u.FamilyName.ToLower().Contains(term))
                        .ToListAsync())
                    .ByPerson()
                    .Select(u => new SearchResult
                    {
                        Name = $"{u.GivenName} {u.FamilyName}",
                        Subtitle = u.UserName,
                        Controller = "ApplicationUsers",
                        Id = u.Id
                    });
                Add(model, "Users", "bi bi-person entity-icon-user", users);
            }

            // Groups: as the Groups list (GroupsController.Index).
            var groups = await _context.Group
                .Include(g => g.MemberUsers)
                .Include(g => g.MemberGroups)
                .Include(g => g.Parent)
                .Where(g => g.Name.ToLower().Contains(term))
                .ToListAsync();
            AddResources(model, "Groups", nameof(Group),
                await ListVisibility.VisibleGroupsAsync(_authorization, user, groups));

            // Organizations: as the Organizations list (OrganizationalUnitsController.Index).
            var orgs = await _context.OrgUnit
                .Include(o => o.Parent)
                .Include(o => o.ResourceType)
                .Where(o => o.Name.ToLower().Contains(term))
                .ToListAsync();
            AddResources(model, "Organizations", nameof(OrganizationalUnit),
                await ListVisibility.VisibleOrganizationsAsync(_authorization, user, orgs));

            // Annotated volumes: as the Annotated Volumes list (AnnotationContextsController.Index).
            var contexts = await _context.AnnotationContexts
                .Include(v => v.Parent)
                .Include(v => v.UsersWithPermissions)
                .Include(v => v.GroupsWithPermissions)
                .Where(v => v.Name.ToLower().Contains(term))
                .ToListAsync();
            AddResources(model, "Annotated Volumes", nameof(AnnotationContext),
                await _authorization.FilterAccessibleResourcesAsync(_context, user, contexts, nameof(AnnotationContext)));

            // Volumes have no list page: a volume is shown through the annotated volumes that use it, and only those
            // the user can see on the Annotated Volumes list.
            var volumeIds = await _context.Volumes
                .Where(v => v.Name.ToLower().Contains(term))
                .Select(v => v.Id)
                .ToListAsync();
            if (volumeIds.Count > 0)
            {
                var usingContexts = await _context.AnnotationContexts
                    .Include(v => v.Parent)
                    .Include(v => v.Volume)
                    .Include(v => v.UsersWithPermissions)
                    .Include(v => v.GroupsWithPermissions)
                    .Where(v => v.VolumeId.HasValue && volumeIds.Contains(v.VolumeId.Value))
                    .ToListAsync();
                var visible = await _authorization.FilterAccessibleResourcesAsync(_context, user, usingContexts, nameof(AnnotationContext));
                var volumes = visible
                    .GroupBy(v => v.Volume)
                    .ByName(g => g.Key.Name)
                    .Select(g => new SearchResult
                    {
                        Name = g.Key.Name,
                        Children = g.ByName().Select(ResultFor).ToList()
                    });
                Add(model, "Volumes", "bi bi-images", volumes);
            }

            // Annotation servers and services: as their lists (FilterAccessibleResourcesAsync).
            var servers = await _context.AnnotationServers
                .Include(s => s.Parent)
                .Include(s => s.UsersWithPermissions)
                .Include(s => s.GroupsWithPermissions)
                .Where(s => s.Name.ToLower().Contains(term))
                .ToListAsync();
            AddResources(model, "Annotation Servers", nameof(AnnotationServer),
                await _authorization.FilterAccessibleResourcesAsync(_context, user, servers, nameof(AnnotationServer)));

            var correction = await _context.CorrectionServices
                .Include(s => s.Parent)
                .Include(s => s.UsersWithPermissions)
                .Include(s => s.GroupsWithPermissions)
                .Where(s => s.Name.ToLower().Contains(term))
                .ToListAsync();
            AddResources(model, "Correction Services", nameof(CorrectionService),
                await _authorization.FilterAccessibleResourcesAsync(_context, user, correction, nameof(CorrectionService)));

            var segmentation = await _context.SegmentationServices
                .Include(s => s.Parent)
                .Include(s => s.UsersWithPermissions)
                .Include(s => s.GroupsWithPermissions)
                .Where(s => s.Name.ToLower().Contains(term))
                .ToListAsync();
            AddResources(model, "Segmentation Services", nameof(SegmentationService),
                await _authorization.FilterAccessibleResourcesAsync(_context, user, segmentation, nameof(SegmentationService)));

            // One match opens its page; a volume opens when exactly one visible annotated volume uses it.
            if (model.Count == 1)
            {
                var only = model.Groups.Single().Items.Single();
                if (only.Children?.Count == 1)
                    only = only.Children.Single();
                if (only.Controller != null)
                    return RedirectToAction("Details", only.Controller, new { id = only.Id });
            }

            return View(model);
        }

        private static SearchResult ResultFor(Resource resource) => new SearchResult
        {
            Name = resource.Name,
            Controller = PermissionsEditViewModel.DetailsControllerFor(resource.ResourceTypeId),
            Id = resource.Id.ToString()
        };

        private static void AddResources<T>(SearchViewModel model, string heading, string resourceTypeId, IEnumerable<T> resources)
            where T : Resource =>
            Add(model, heading, ObjectHeaderViewModel.IconFor(resourceTypeId), resources.ByName().Select(ResultFor));

        private static void Add(SearchViewModel model, string heading, string icon, IEnumerable<SearchResult> results)
        {
            var list = results.Take(SearchViewModel.MaxPerType + 1).ToList();
            if (list.Count == 0)
                return;

            model.Groups.Add(new SearchResultGroup
            {
                Heading = heading,
                Icon = icon,
                Truncated = list.Count > SearchViewModel.MaxPerType,
                Items = list.Take(SearchViewModel.MaxPerType).ToList()
            });
        }
    }
}
