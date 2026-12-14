using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Viking.Identity.Data;
using Viking.Identity.Models;
using Viking.Identity.Server.Authorization;
using Viking.Identity.Server.Extensions.Services;
using Viking.Identity.Server.WebManagement.Models.UserViewModels;

namespace Viking.Identity.Server.WebManagement.Controllers
{
    [Authorize]
    [Route("[controller]/[action]")]
    public class ApplicationUsersController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly IAuthorizationService _authorizationService;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ILogger<ApplicationUsersController> _logger;
        private readonly UserTokenRevocation _tokenRevocation;

        public ApplicationUsersController(
            ApplicationDbContext context,
            IAuthorizationService authorizationService,
            UserManager<ApplicationUser> userManager,
            ILogger<ApplicationUsersController> logger,
            UserTokenRevocation tokenRevocation)
        {
            _tokenRevocation = tokenRevocation;
            _context = context;
            _authorizationService = authorizationService;
            _userManager = userManager;
            _logger = logger;
        }

        // GET: ApplicationUsers
        [Authorize(Roles = Special.Roles.Admin)]
        public async Task<IActionResult> Index()
        {
            return View((await _context.ApplicationUser.Include("GroupAssignments").ToListAsync()).ByPerson().ToList());
        }

        public ActionResult ReturnChallengeOrForbidOnFailedAuthorization()
        {
            return User.Identity.IsAuthenticated ? new ForbidResult() : (ActionResult)Challenge();
        }

        // GET: ApplicationUsers/Details/5
        [Authorize(Roles = Special.Roles.Admin)]
        public async Task<IActionResult> Details(string id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var applicationUser = await _context.ApplicationUser
                .Include(u => u.GroupAssignments)
                    .ThenInclude(ga => ga.Group)
                .Include(u => u.PermissionsHeld)
                    .ThenInclude(p => p.Resource)
                .SingleOrDefaultAsync(m => m.Id == id);
            
            if (applicationUser == null)
            {
                return NotFound();
            }

            // Get user's groups (recursive)
            var recursiveGroups = await _context.RecursiveMemberOfGroups(id);
            
            // Get volumes user has access to
            var userVolumeIds = await _context.GrantedUserPermissions
                .Where(gup => gup.UserId == id)
                .Select(gup => gup.ResourceId)
                .Distinct()
                .ToListAsync();

            var volumes = await _context.AnnotationContexts
                .Where(v => userVolumeIds.Contains(v.Id))
                .Include(v => v.Parent)
                .Include(v => v.UsersWithPermissions.Where(gup => gup.UserId == id))
                .ToListAsync();

            ViewBag.RecursiveGroups = recursiveGroups.Where(g => g != null).ByName().ToList();
            ViewBag.UserGroups = applicationUser.GroupAssignments?.Select(ga => ga.Group).Where(g => g != null).ByName().ToList() ?? new List<Group>();
            ViewBag.AnnotationContexts = volumes.ByOrganization().ToList();

            return View(applicationUser);
        }

        // GET: ApplicationUsers/Create
        public IActionResult Create()
        {
            return RedirectToAction("Register", "Account");
        }

        // POST: ApplicationUsers/Create
        // To protect from overposting attacks, please enable the specific properties you want to bind to, for 
        // more details see http://go.microsoft.com/fwlink/?LinkId=317598.
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Special.Roles.Admin)]
        public async Task<IActionResult> Create([Bind("Id,UserName,NormalizedUserName,Email,NormalizedEmail,EmailConfirmed,PhoneNumber,PhoneNumberConfirmed,TwoFactorEnabled,LockoutEnd,LockoutEnabled,AccessFailedCount")] ApplicationUser applicationUser)
        {
            if (ModelState.IsValid)
            {
                _context.Add(applicationUser);
                await _context.SaveChangesAsync();

                return RedirectToAction(nameof(Index));
            }
            return View(applicationUser);
        }

        // GET: ApplicationUsers/Edit/5
        public async Task<IActionResult> Edit(string id)
        {
            if (id == null)
            {
                return NotFound();
            }

            if (!IsUserAnAdminOrSelf(id))
            {
                return Forbid();
            }

            var applicationUser = await _context.ApplicationUser.Include("GroupAssignments.Group").SingleOrDefaultAsync(m => m.Id == id);
            if (applicationUser == null)
            {
                return NotFound();
            }

            ViewBag.IsAdmin = User.IsInRole(Special.Roles.Admin);
            ViewBag.IsAIAuthorityFigure = await _userManager.IsInRoleAsync(applicationUser, Special.Roles.AIAuthorityFigure);
            return View(applicationUser);
        }

        /// <summary>
        /// True when the caller is an Administrator or the account identified by <paramref name="userId"/>.
        /// Compares ASP.NET Identity user id from the cookie, not email or username.
        /// </summary>
        private bool IsUserAnAdminOrSelf(string userId)
        {
            if (string.IsNullOrEmpty(userId))
            {
                return false;
            }

            if (User.IsInRole(Special.Roles.Admin))
            {
                return true;
            }

            return string.Equals(_userManager.GetUserId(User), userId, StringComparison.Ordinal);
        }

        // POST: ApplicationUsers/Edit/5
        // To protect from overposting attacks, please enable the specific properties you want to bind to, for 
        // more details see http://go.microsoft.com/fwlink/?LinkId=317598.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(string id, [Bind("Id,FamilyName,GivenName,UserName,NormalizedUserName,Email,NormalizedEmail,EmailConfirmed,PasswordHash,SecurityStamp,ConcurrencyStamp,PhoneNumber,PhoneNumberConfirmed,TwoFactorEnabled,LockoutEnd,LockoutEnabled,AccessFailedCount")] ApplicationUser applicationUser, bool isAIAuthorityFigure = false)
        {
            //Ensure the user is in the Access manager role or the owner of the account
            if(!this.User.Identity.IsAuthenticated)
            {
                return Unauthorized();
            }
              
            if (id != applicationUser.Id)
            {
                return NotFound();
            }

            if (ModelState.IsValid)
            {
                //Ensure that only admins can edit, and that users can edit their own page
                if(!IsUserAnAdminOrSelf(id))
                {
                    return Unauthorized();
                }

                // Always reload the user from database to get the latest concurrency stamp
                var currentUser = await _context.ApplicationUser
                    .Include("GroupAssignments.Group")
                    .SingleOrDefaultAsync(u => u.Id == applicationUser.Id);
                
                if (currentUser == null)
                {
                    return NotFound();
                }
                
                // Update the current user's properties with the new values from the form
                currentUser.FamilyName = applicationUser.FamilyName;
                currentUser.GivenName = applicationUser.GivenName;
                currentUser.UserName = applicationUser.UserName;
                currentUser.Email = applicationUser.Email;
                currentUser.NormalizedEmail = applicationUser.NormalizedEmail;
                currentUser.PhoneNumber = applicationUser.PhoneNumber;

                if (User.IsInRole(Special.Roles.Admin))
                {
                    currentUser.NormalizedUserName = applicationUser.NormalizedUserName;
                    currentUser.EmailConfirmed = applicationUser.EmailConfirmed;
                    currentUser.PhoneNumberConfirmed = applicationUser.PhoneNumberConfirmed;
                    currentUser.TwoFactorEnabled = applicationUser.TwoFactorEnabled;
                    currentUser.LockoutEnd = applicationUser.LockoutEnd;
                    currentUser.LockoutEnabled = applicationUser.LockoutEnabled;
                    currentUser.AccessFailedCount = applicationUser.AccessFailedCount;
                }
                
                try
                {
                    _context.Update(currentUser);
                    await _context.SaveChangesAsync();
                }
                catch (DbUpdateConcurrencyException)
                {
                    // If we still get a concurrency exception, show error to user
                    ModelState.AddModelError("", "The record you attempted to edit was modified by another user after you got the original value. Please refresh and try again.");
                    ViewBag.IsAdmin = User.IsInRole(Special.Roles.Admin);
                    ViewBag.IsAIAuthorityFigure = await _userManager.IsInRoleAsync(currentUser, Special.Roles.AIAuthorityFigure);
                    return View(currentUser);
                }

                // The review site admits AI Authority Figures only; only an Administrator may change who they are.
                if (User.IsInRole(Special.Roles.Admin) &&
                    isAIAuthorityFigure != await _userManager.IsInRoleAsync(currentUser, Special.Roles.AIAuthorityFigure))
                {
                    var roleResult = isAIAuthorityFigure
                        ? await _userManager.AddToRoleAsync(currentUser, Special.Roles.AIAuthorityFigure)
                        : await _userManager.RemoveFromRoleAsync(currentUser, Special.Roles.AIAuthorityFigure);
                    if (!roleResult.Succeeded)
                    {
                        foreach (var error in roleResult.Errors)
                            ModelState.AddModelError("", error.Description);
                        ViewBag.IsAdmin = true;
                        ViewBag.IsAIAuthorityFigure = !isAIAuthorityFigure;
                        return View(currentUser);
                    }
                }
                return RedirectToAction(nameof(Index));
            }
            return View(applicationUser);
        }

        [Authorize(Roles = Special.Roles.Admin)]
        public async Task<IActionResult> EditOrganizations(string id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var applicationUser = await _context.ApplicationUser.Include("GroupAssignments").SingleOrDefaultAsync(m => m.Id == id);
            if (applicationUser == null)
            {
                return NotFound();
            }
             
             
            var groups = await _context.Group.Include("GroupAssignments").ToListAsync();

            var groupEditDetails = groups.ByName().Select(org => new GroupSelectedViewModel
            {
                Name = org.Name,
                Id = org.Id,
                Selected = applicationUser.GroupAssignments.Any(oa => oa.GroupId == org.Id)
            }).ToList();

            var UserOrganizations = new UserGroupsViewModel { Id = id, Name = applicationUser.UserName, Organizations = groupEditDetails };

            if (groupEditDetails == null)
            {
                return NotFound();
            }

            return View(UserOrganizations);
        }

        // POST: ApplicationUsers/Edit/5
        // To protect from overposting attacks, please enable the specific properties you want to bind to, for 
        // more details see http://go.microsoft.com/fwlink/?LinkId=317598.
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Special.Roles.Admin)]
        public async Task<IActionResult> EditOrganizations(string id, [Bind("Id, Name")] UserGroupsViewModel applicationUser, [Bind] IEnumerable<GroupSelectedViewModel> UserOrganizations)
        {
            if (id != applicationUser.Id)
            {
                return NotFound();
            }

            ///Check that the user has the right to alter group membership in every affected group
            var groups = _context.Group.Where(g => UserOrganizations.Any(uo => uo.Id == g.Id));
            foreach(var group in groups)
            {
                var result = await _authorizationService.AuthorizeAsync(User, group, Operations.GroupAccessManager);
                if (result.Succeeded)
                {
                    continue;
                }
                else
                    return ReturnChallengeOrForbidOnFailedAuthorization();
            }
            /////////////////////////////////////////////////////////////////////////////////////
    

            var user = await _context.ApplicationUser.Include("GroupAssignments").SingleOrDefaultAsync(u => u.Id == id);
            if (user == null)
            {
                return NotFound();
            }

            if (ModelState.IsValid)
            {
                try
                {
                    foreach(var org in UserOrganizations)
                    {
                        user.UpdateGroupMembership(org); 
                    } 

                    _context.Update(user);
                    await _context.SaveChangesAsync();
                }
                catch (DbUpdateConcurrencyException)
                {
                    // Handle concurrency conflicts by reloading the entity and retrying
                    var currentUser = await _context.ApplicationUser
                        .Include("GroupAssignments")
                        .SingleOrDefaultAsync(u => u.Id == applicationUser.Id);
                    
                    if (currentUser == null)
                    {
                        return NotFound();
                    }
                    
                    try
                    {
                        // Apply the group membership changes to the current user
                        foreach(var org in UserOrganizations)
                        {
                            currentUser.UpdateGroupMembership(org); 
                        } 

                        _context.Update(currentUser);
                        await _context.SaveChangesAsync();
                    }
                    catch (DbUpdateConcurrencyException)
                    {
                        // If still failing after reload, show error to user
                        ModelState.AddModelError("", "The record you attempted to edit was modified by another user after you got the original value. Please refresh and try again.");
                        return View(currentUser);
                    }
                }
                return RedirectToAction(nameof(Index));
            }
            return View(user);
        }

        [Authorize(Roles = Special.Roles.Admin)]
        public async Task<IActionResult> SetPassword(string id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var user = await _userManager.FindByIdAsync(id);
            if (user == null)
            {
                return NotFound();
            }

            var model = new AdminSetPasswordViewModel
            {
                UserId = user.Id,
                UserName = user.UserName
            };

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Special.Roles.Admin)]
        public async Task<IActionResult> SetPassword(string id, AdminSetPasswordViewModel model)
        {
            if (id != model.UserId)
            {
                return NotFound();
            }

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = await _userManager.FindByIdAsync(id);
            if (user == null)
            {
                return NotFound();
            }

            IdentityResult result;
            if (await _userManager.HasPasswordAsync(user))
            {
                var token = await _userManager.GeneratePasswordResetTokenAsync(user);
                result = await _userManager.ResetPasswordAsync(user, token, model.NewPassword);
            }
            else
            {
                result = await _userManager.AddPasswordAsync(user, model.NewPassword);
            }

            if (!result.Succeeded)
            {
                AddErrors(result);
                return View(model);
            }

            _logger.LogInformation("Administrator {AdminUser} set password for user {TargetUserId} ({TargetUserName}).",
                User.Identity?.Name, user.Id, user.UserName);
            // An administrator sets a password when the user lost access: sign them out of every app.
            await _tokenRevocation.RevokeAllAsync(user.Id, "an administrator's password set");

            TempData["StatusMessage"] = "Password has been set successfully.";
            return RedirectToAction(nameof(Details), new { id = user.Id });
        }

        // GET: ApplicationUsers/Delete/5
        [Authorize(Roles = Special.Roles.Admin)]
        public async Task<IActionResult> Delete(string id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var applicationUser = await _context.ApplicationUser
                .SingleOrDefaultAsync(m => m.Id == id);
            if (applicationUser == null)
            {
                return NotFound();
            }

            return View(applicationUser);
        }

        // POST: ApplicationUsers/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Special.Roles.Admin)]
        public async Task<IActionResult> DeleteConfirmed(string id)
        {
            var applicationUser = await _context.ApplicationUser.SingleOrDefaultAsync(m => m.Id == id);
            _context.ApplicationUser.Remove(applicationUser);
            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Index));
        }

        /// <summary>
        /// Admin page listing every permission the user holds: direct grants (revocable here) and grants inherited
        /// through group membership (shown with the group, revoked on the group).
        /// </summary>
        // GET: ApplicationUsers/Permissions/5
        [Authorize(Roles = Special.Roles.Admin)]
        public async Task<IActionResult> Permissions(string id)
        {
            if (id == null)
                return NotFound();

            var user = await _context.ApplicationUser.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id);
            if (user == null)
                return NotFound();

            var direct = (await _context.GrantedUserPermissions.AsNoTracking()
                .Where(g => g.UserId == id)
                .Select(g => new { g.ResourceId, g.Resource.Name, g.Resource.ResourceTypeId, g.PermissionId })
                .ToListAsync())
                .GroupBy(g => g.ResourceId)
                .Select(grp => new UserDirectGrantRow
                {
                    ResourceId = grp.Key,
                    ResourceName = grp.First().Name,
                    ResourceType = grp.First().ResourceTypeId,
                    Permissions = [.. grp.Select(g => g.PermissionId).OrderBy(p => p)]
                })
                .OrderBy(r => r.ResourceType).ThenBy(r => r.ResourceName)
                .ToList();

            var groups = (await _context.RecursiveMemberOfGroups(id)).Where(g => g != null).DistinctBy(g => g.Id).ToList();
            var groupIds = groups.Select(g => g.Id).ToList();
            var groupNames = groups.ToDictionary(g => g.Id, g => g.Name);

            var inherited = (await _context.GrantedGroupPermissions.AsNoTracking()
                .Where(g => groupIds.Contains(g.GroupId))
                .Select(g => new { g.ResourceId, g.Resource.Name, g.Resource.ResourceTypeId, g.PermissionId, g.GroupId })
                .ToListAsync())
                .Select(g => new UserInheritedGrantRow
                {
                    ResourceId = g.ResourceId,
                    ResourceName = g.Name,
                    ResourceType = g.ResourceTypeId,
                    PermissionId = g.PermissionId,
                    GroupId = g.GroupId,
                    GroupName = groupNames[g.GroupId]
                })
                .OrderBy(r => r.ResourceType).ThenBy(r => r.ResourceName).ThenBy(r => r.PermissionId)
                .ToList();

            return View(new UserAllPermissionsViewModel { UserId = user.Id, UserName = user.UserName, Direct = direct, Inherited = inherited });
        }

        /// <summary>
        /// Revokes one direct grant, or every direct grant on the resource when <paramref name="permissionId"/> is empty.
        /// Group-inherited grants are not touched. Admin only; the redirect goes back to the user's permissions page.
        /// </summary>
        // POST: ApplicationUsers/RevokePermission
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = Special.Roles.Admin)]
        public async Task<IActionResult> RevokePermission(string id, long resourceId, string permissionId)
        {
            var grants = await _context.GrantedUserPermissions
                .Where(g => g.UserId == id && g.ResourceId == resourceId && (string.IsNullOrEmpty(permissionId) || g.PermissionId == permissionId))
                .ToListAsync();

            if (grants.Count == 0)
            {
                TempData["StatusMessage"] = "Error: that permission is no longer granted.";
            }
            else
            {
                _context.GrantedUserPermissions.RemoveRange(grants);
                await _context.SaveChangesAsync();
                _logger.LogInformation("{Admin} revoked {Count} permission(s) on resource {ResourceId} from user {UserId}",
                    User.Identity?.Name, grants.Count, resourceId, id);
                TempData["StatusMessage"] = $"Revoked {grants.Count} permission(s).";
            }

            return RedirectToAction(nameof(Permissions), new { id });
        }

        private bool ApplicationUserExists(string id)
        {
            return _context.ApplicationUser.Any(e => e.Id == id);
        }

        private void AddErrors(IdentityResult result)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }
        }
    }
}
