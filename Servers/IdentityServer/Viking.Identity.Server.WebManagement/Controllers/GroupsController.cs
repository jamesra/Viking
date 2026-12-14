using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Viking.Identity.Data;
using Viking.Identity.Models;
using Viking.Identity.Server.WebManagement.Helpers;
using Viking.Identity.Server.Authorization;
using Viking.Identity.Server.WebManagement.Models.UserViewModels;

namespace Viking.Identity.Server.WebManagement.Controllers
{
    [Authorize]
    public class GroupsController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly IPermissionsViewModelHelper _permissionsHelper;
        private readonly IAuthorizationService _authorization;

        public GroupsController(ApplicationDbContext context, IAuthorizationService authorization, IPermissionsViewModelHelper permissionsHelper)
        {
            _context = context;
            _authorization = authorization;
            _permissionsHelper = permissionsHelper;
        }

        // GET: Organizations
        public async Task<IActionResult> Index()
        {
            var allGroups = await _context.Group
                .Include(g => g.MemberUsers)
                .Include(g => g.MemberGroups)
                .Include(g => g.Parent)
                .ToListAsync();

            var isSiteAdmin = User.IsInRole(Special.Roles.Admin);
            var visible = new List<Group>();
            foreach (var group in allGroups)
            {
                // Software groups are bookkeeping for site administrators only.
                if (Special.Groups.IsSoftware(group.Name) && group.ParentID == null && !isSiteAdmin)
                    continue;
                if (await CanAdministerGroup(group))
                    visible.Add(group);
            }

            ViewBag.AdministratorCount = await _context.GetUsersInAdminRole().CountAsync();
            return View(visible);
        }

        // GET: Organizations/Details/5
        public async Task<IActionResult> Details(long? id)
        {
            if (id == null)
            {
                return NotFound();
            }
              
            var organization = await _context.Group
                .Include(g => g.UsersWithPermissions).ThenInclude(g => g.PermittedUser)
                .Include(g => g.GroupsWithPermissions).ThenInclude(g => g.PermittedGroup)
                .Include(g => g.ResourceType.Permissions)
                .Include(g => g.Parent)
                .Include("MemberUsers.User")
                //.Include(g => g.MemberUsers)
                //.Include(g => g.MemberGroups)
                .Include("MemberGroups.Member")
                .Include(g => g.MemberOfGroups)
                .Include(g => g.PermissionsHeld)
                .Include(g => g.MemberOfGroups).ThenInclude(mog => mog.Container)
                .Include(g => g.MemberResources).ThenInclude(mr => mr.Resource)
               .SingleOrDefaultAsync(m => m.Id == id);

            if (organization == null)
            {
                return NotFound();
            }

            if (false == await CanAdministerGroup(organization) ||
                (Special.Groups.IsSoftware(organization.Name) && organization.ParentID == null && !User.IsInRole(Special.Roles.Admin)))
            {
                return Forbid();
            }

            ViewBag.AccessManagers = (await _context.GetGroupAccessManagers(id.Value).ToListAsync()).ByPerson().Select(u => u.UserName).ToList();

            // Administrators has no stored members: they come from the Administrator role.
            if (organization.Id == Special.Groups.Administrators.Id)
                ViewBag.DerivedMembers = (await _context.GetUsersInAdminRole().ToListAsync()).ByPerson().ToList();

            return View(organization);
        }

        // GET: Organizations/Create
        public async Task<IActionResult> Create(long? parentOrgId = null)
        {
            if (parentOrgId.HasValue && parentOrgId.Value > 0)
            {
                var probe = new Group { ParentID = parentOrgId.Value, ResourceTypeId = nameof(Group) };
                if (false == await _authorization.IsParentOrgUnitAdminAsync(HttpContext.User, probe))
                {
                    return Forbid();
                }
            }

            CreateGroupViewModel groupModel = new CreateGroupViewModel()
            {
                Members = new GroupMembershipViewModel()
                {
                    UserList = _context.Users.OrderBy(u => u.UserName).Select(u => new UserSelectedViewModel
                    {
                        Id = u.Id,
                        Name = u.UserName,
                        Selected = false
                    }).ToList(),
                    GroupList = _context.Group.Where(mg => mg.Id != Special.Groups.Administrators.Id).OrderBy(mg => mg.Name).Select(mg => new GroupSelectedViewModel
                    {
                        Id = mg.Id,
                        Name = mg.Name,
                        Selected = false
                    }).ToList(),
                    ResourceList = await ResourceSelectedViewModel.ListAsync(_context, ResourceSelectedViewModelExtensions.GroupMemberResourceTypes, new HashSet<long>()),
                }
            };

            if (parentOrgId.HasValue && parentOrgId.Value > 0)
            {
                groupModel.ParentId = parentOrgId.Value;
            }

            ViewBag.AvailableParents = OrgUnitSelectListHelper.AvailableParents(_context, groupModel.ParentId);

            return View(groupModel);
        }

        [HttpGet]
        public async Task<IActionResult> CreateContinue([Bind("Id,Name,Description,ParentId")] CreateResourceViewModel model)
        {
            //Continues creation after user selects a resource type

            CreateGroupViewModel groupModel = new CreateGroupViewModel()
            {
                Name = model.Name,
                Description = model.Description,
                ParentId = model.ParentId,
                Members = new GroupMembershipViewModel()
                {
                    UserList = _context.Users.OrderBy(u => u.UserName).Select(u => new UserSelectedViewModel
                    {
                        Id = u.Id,
                        Name = u.UserName,
                        Selected = false
                    }).ToList(),
                    GroupList = _context.Group.Where(mg => mg.Id != Special.Groups.Administrators.Id).OrderBy(mg => mg.Name).Select(mg => new GroupSelectedViewModel
                    {
                        Id = mg.Id,
                        Name = mg.Name,
                        Selected = false
                    }).ToList(),
                    ResourceList = await ResourceSelectedViewModel.ListAsync(_context, ResourceSelectedViewModelExtensions.GroupMemberResourceTypes, new HashSet<long>()),
                } 
            };

            ViewBag.AvailableParents = OrgUnitSelectListHelper.AvailableParents(_context, model.ParentId);

            return View(nameof(Create), groupModel);
        }

        // POST: Organizations/Create
        // To protect from overposting attacks, please enable the specific properties you want to bind to, for 
        // more details see http://go.microsoft.com/fwlink/?LinkId=317598.
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Special.Roles.Admin)]
        public async Task<IActionResult> Create([Bind("Name,ParentId,Description,Members")] CreateGroupViewModel model)
        {
            long? ParentID = (model.ParentId.Value != 0 ? model.ParentId : default) ?? default;
            
            Group group = new Group()
            {
                Name = model.Name,
                ParentID = ParentID,
                Description = model.Description,
                ResourceTypeId = nameof(Group)
            };

            if (false == await _authorization.IsParentOrgUnitAdminAsync(HttpContext.User, group))
            {
                return Unauthorized();
            }

            if (ModelState.IsValid)
            {
                group.UpdateUserMembership(model.Members.UserList);
                group.UpdateGroupMembership(model.Members.GroupList);
                group.UpdateResourceMembership(model.Members.ResourceList);
                _context.Group.Add(group);
                await _context.SaveChangesAsync();
                return RedirectToAction(nameof(Index));
            }

            ViewBag.AvailableParents = OrgUnitSelectListHelper.AvailableParents(_context, model.ParentId);

            return View(group);
        }

        
          
        // GET: Organizations/Edit/5
        public async Task<IActionResult> Edit(long? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var refusal = SiteDefinedEditRefusal(id.Value);
            if (refusal != null)
                return refusal;

            //Determine which groups we are already a member of, this prevents cycles
            List<Group> AlreadyMemberOf = await _context.RecursiveMemberOfGroups(id.Value,false);

            // One projection that both Includes every collection and OUTER APPLYs the user and group lists joined them into a
            // cartesian product (about 45 s for a 36-user, 13-group database). Load the group on its own as a split query,
            // then fetch the membership sets with small queries.
            var group = await _context.Group
                .AsSplitQuery()
                .Include(g => g.GroupsWithPermissions)
                .Include(g => g.UsersWithPermissions)
                .Include(g => g.ResourceType.Permissions)
                .Include(g => g.MemberOfGroups)
                .Include(g => g.PermissionsHeld)
                .Include(g => g.MemberUsers)
                .Include(g => g.MemberGroups)
                .Include(g => g.MemberResources)
                .Include(g => g.Parent)
                .SingleOrDefaultAsync(g => g.Id == id);

            GroupEditViewModel groupEditDetails = null;
            if (group != null)
            {
                HashSet<string> memberUserIds = [.. group.MemberUsers.Select(m => m.UserId)];
                HashSet<long> memberGroupIds = [.. group.MemberGroups.Select(m => m.MemberGroupId)];
                HashSet<long> alreadyMemberOfIds = [.. AlreadyMemberOf.Select(am => am.Id)];

                groupEditDetails = new GroupEditViewModel
                {
                    Group = group,
                    Members = new GroupMembershipViewModel()
                    {
                        UserList = (await _context.Users.AsNoTracking().OrderBy(u => u.UserName)
                            .Select(u => new { u.Id, u.UserName }).ToListAsync())
                            .Select(u => new UserSelectedViewModel { Id = u.Id, Name = u.UserName, Selected = memberUserIds.Contains(u.Id) }).ToList(),
                        GroupList = (await _context.Group.AsNoTracking().Where(mg => mg.Id != Special.Groups.Administrators.Id).OrderBy(mg => mg.Name)
                            .Select(mg => new { mg.Id, mg.Name }).ToListAsync())
                            .Where(mg => mg.Id != group.Id && alreadyMemberOfIds.Contains(mg.Id) == false)
                            .Select(mg => new GroupSelectedViewModel { Id = mg.Id, Name = mg.Name, Selected = memberGroupIds.Contains(mg.Id) }).ToList(),
                        ResourceList = await ResourceSelectedViewModel.ListAsync(_context, ResourceSelectedViewModelExtensions.GroupMemberResourceTypes,
                            group.MemberResources.Select(m => m.ResourceId).ToHashSet()),
                    },
                    AlreadyMemberOf = AlreadyMemberOf.Select(am => am.Name).ToList()
                };
            }

            if (groupEditDetails == null)
            {
                return NotFound();
            }

            var authResult = await _authorization.AuthorizeAsync(HttpContext.User, groupEditDetails.Group, Operations.GroupAccessManager);
            if(authResult.Succeeded == false)
            {
                if (false == await _authorization.IsParentOrgUnitAdminAsync(HttpContext.User, groupEditDetails.Group))
                    return Unauthorized();
            }

            ViewBag.AvailableParents = OrgUnitSelectListHelper.AvailableParents(_context, groupEditDetails.Group.ParentID);

            return View(groupEditDetails);
        }

        // POST: Organizations/Edit/5
        // To protect from overposting attacks, please enable the specific properties you want to bind to, for 
        // more details see http://go.microsoft.com/fwlink/?LinkId=317598.
        [HttpPost]
        [ValidateAntiForgeryToken] 
        public async Task<IActionResult> Edit(long id, [Bind("Group", "Members", "Children")] GroupEditViewModel groupDetails)
        {
            if (id != groupDetails.Group.Id)
            {
                return NotFound();
            }

            var refusal = SiteDefinedEditRefusal(id);
            if (refusal != null)
                return refusal;

            var group = await _context.Group
                .Include(g => g.GroupsWithPermissions)
                .Include(g => g.UsersWithPermissions)
                .Include(g => g.ResourceType.Permissions)
                .Include(g => g.MemberOfGroups)
                .Include(g => g.PermissionsHeld)
                .Include(g => g.MemberUsers)
                .Include(g => g.MemberGroups)
                .Include(g => g.MemberResources)
                .SingleOrDefaultAsync(m => m.Id == id);

            if (group == null)
            {
                return NotFound();
            }

            if (false == await _authorization.IsGroupAccessManagerAsync(HttpContext.User, group) &&
                false == await _authorization.IsParentOrgUnitAdminAsync(HttpContext.User, group))
            {
                return Unauthorized();
            }

            if (groupDetails.Group.ParentID != group.ParentID)
            {
                var reparentProbe = new Group
                {
                    ParentID = groupDetails.Group.ParentID,
                    ResourceTypeId = nameof(Group)
                };
                if (false == await _authorization.IsParentOrgUnitAdminAsync(HttpContext.User, reparentProbe))
                {
                    return Forbid();
                }
            }
             
            if (ModelState.IsValid)
            {
                try
                {
                    if (Special.Groups.IsSiteDefined(group.Id))
                    {
                        // Domain Experts (the only editable site-defined group, site administrators only): people only.
                        // Name, description and owner stay, so it can't be moved under a unit whose administrators
                        // would then manage it; nesting a group would hand membership to that group's managers.
                        group.UpdateUserMembership(groupDetails.Members.UserList);
                    }
                    else
                    {
                        group.Name = groupDetails.Group.Name;
                        group.Description = groupDetails.Group.Description;
                        group.ParentID = groupDetails.Group.ParentID;

                        group.UpdateUserMembership(groupDetails.Members.UserList);
                        group.UpdateGroupMembership(groupDetails.Members.GroupList);
                        group.UpdateResourceMembership(groupDetails.Members.ResourceList);
                    }
                    /*
                    foreach(UserSelectedViewModel user in usersSelected)
                    {
                        var ExistingMapping = organization.OrganizationAssignments.FirstOrDefault(u => u.UserId == user.Id);

                        if (user.Selected)
                        {
                            if (ExistingMapping == null)
                            {
                                //Create the mapping
                                OrganizationAssignment oa = new OrganizationAssignment() { OrganizationId = organization.Id, UserId = user.Id };
                                organization.OrganizationAssignments.Add(oa);
                            }
                        }
                        else
                        {
                            if(ExistingMapping != null)
                            {
                                //Remove the mapping
                                organization.OrganizationAssignments.Remove(ExistingMapping);
                            }
                        }
                    }*/
                    
                    _context.Update(group);
                    await _context.SaveChangesAsync(); 
                }
                catch (DbUpdateConcurrencyException)
                {
                    if (!OrganizationExists(group.Id))
                    {
                        return NotFound();
                    }
                    else
                    {
                        throw;
                    }
                } 

                return RedirectToAction(nameof(Index));
            }

            ViewBag.AvailableParents = OrgUnitSelectListHelper.AvailableParents(_context, groupDetails.Group.ParentID);
            return View(groupDetails);
        }

        // GET: Organizations/Delete/5
        public async Task<IActionResult> Delete(long? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            if (Special.Groups.IsSiteDefined(id.Value))
            {
                TempData["ErrorMessage"] = "Site-defined groups cannot be deleted.";
                return RedirectToAction(nameof(Details), new { id = id.Value });
            }

            var authResult = await _authorization.AuthorizeAsync(HttpContext.User, id.Value, Operations.GroupAccessManager);
            if (authResult.Succeeded == false)
            {
                return Unauthorized();
            }

            var organization = await _context.Group
                .SingleOrDefaultAsync(m => m.Id == id);
            if (organization == null)
            {
                return NotFound();
            }

            if (false == await CanAdministerGroup(organization))
            {
                return Forbid();
            }

            return View(organization);
        }

        // POST: Organizations/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Special.Roles.Admin)]
        public async Task<IActionResult> DeleteConfirmed(long id)
        {
            if (Special.Groups.IsSiteDefined(id))
            {
                TempData["ErrorMessage"] = "Site-defined groups cannot be deleted.";
                return RedirectToAction(nameof(Details), new { id = id });
            }

            var group = await _context.Group
                .Include(g => g.MemberGroups)
                .SingleOrDefaultAsync(m => m.Id == id);
            if(group == null)
            {
                return NotFound();
            }

            if (false == await _authorization.IsGroupAccessManagerAsync(HttpContext.User, group) &&
                false == await _authorization.IsParentOrgUnitAdminAsync(HttpContext.User, group))
            {
                return Unauthorized();
            }

            foreach (var memberGroupAssignment in group.MemberGroups)
            {
                _context.GroupToGroupAssignments.Remove(memberGroupAssignment);
            }

            _context.Group.Remove(group);
            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Index));
        }

        private bool OrganizationExists(long id)
        {
            return _context.Group.Any(e => e.Id == id);
        }

        /// <summary>
        /// Null when the group may be edited. Site-defined groups are fixed, except Domain Experts, whose people only a
        /// site Administrator edits; the others redirect to Details with the reason.
        /// </summary>
        private IActionResult SiteDefinedEditRefusal(long id)
        {
            if (!Special.Groups.IsSiteDefined(id))
                return null;

            if (id == Special.Groups.DomainExperts.Id)
                return User.IsInRole(Special.Roles.Admin) ? null : Forbid();

            TempData["ErrorMessage"] = id == Special.Groups.Everyone.Id
                ? "The Everyone group is a site-defined group that cannot be edited. All users are automatically members of this group."
                : id == Special.Groups.Administrators.Id
                    ? "The Administrators group is read-only: its members are the users in the Administrator role (User Role Assignments)."
                    : "Site-defined groups cannot be edited.";
            return RedirectToAction(nameof(Details), new { id });
        }

        private async Task<bool> CanAdministerGroup(Group group)
        {
            if (group == null)
                return false;
            if (User.IsInRole(Special.Roles.Admin))
                return true;
            return await _authorization.IsGroupAccessManagerAsync(HttpContext.User, group)
                || await _authorization.IsParentOrgUnitAdminAsync(HttpContext.User, group);
        }
          
    }
}
