using Viking.Identity.Data;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Viking.Identity.Models;

namespace Viking.Identity.Data
{
    public static class ApplicationDBContextExtensions
    {
        /// <summary>
        /// Users in an administrative role for the entire site
        /// </summary>
        /// <param name="context"></param>
        /// <param name="ResourceId"></param>
        /// <param name="PermissionId"></param>
        /// <returns></returns>
        public static IQueryable<ApplicationUser> GetUsersInAdminRole(this ApplicationDbContext context)
        {
            var permitted_users = from user in context.Users
                                  join ur in context.UserRoles on user.Id equals ur.UserId
                                  join role in context.Roles on ur.RoleId equals role.Id
                                  where role.Name == Special.Roles.Admin
                                  select user;

            return permitted_users;
        }

        public static IQueryable<ApplicationUser> GetGroupAccessManagers(this ApplicationDbContext context, long ResourceId)
        {
            return context.GetPermittedUsers(ResourceId, GroupPermission.AccessManager.Id());
        }

        public static Task<bool> IsOrgAdministrator(this ApplicationDbContext context, long GroupId, string UserId)
        {
            return context.IsUserPermitted(GroupId, UserId, OrgUnitPermission.Admin.Id());
        }

        public static Task<bool> IsGroupAccessManager(this ApplicationDbContext context, long GroupId, string UserId)
        {
            return context.IsUserPermitted(GroupId, UserId, GroupPermission.AccessManager.Id());
        }

        private static readonly string[] ApiFacingResourceTypeIds = Special.ResourceTypes.ApiFacing;

        /// <summary>
        /// Resolves a resource by numeric id or by name. When looking up by name, prefers
        /// API-facing types so Group/OrgUnit name collisions (e.g. "Yiu") do not win, and among those
        /// prefers AnnotationServer, then Volume, then SegmentationService.
        /// Clients send names in scope form, with spaces as '-' ("Neitz-NM-Repair" for "Neitz NM Repair"), so a name
        /// that matches nothing literally is tried again with '-' read as a space.
        /// </summary>
        public static async Task<Resource> FindApiFacingResourceAsync(this ApplicationDbContext context, string resourceIdOrName)
        {
            if (long.TryParse(resourceIdOrName, out var resourceId))
            {
                return await context.Resource.FirstOrDefaultAsync(r =>
                    r.Id == resourceId && ApiFacingResourceTypeIds.Contains(r.ResourceTypeId));
            }

            var resource = await FindApiFacingResourceByNameAsync(context, resourceIdOrName);
            if (resource == null && resourceIdOrName != null && resourceIdOrName.Contains('-'))
                resource = await FindApiFacingResourceByNameAsync(context, resourceIdOrName.Replace('-', ' '));

            return resource;
        }

        private static async Task<Resource> FindApiFacingResourceByNameAsync(ApplicationDbContext context, string resourceName)
        {
            var apiFacing = await context.Resource
                .Where(r => r.Name == resourceName && ApiFacingResourceTypeIds.Contains(r.ResourceTypeId))
                .ToListAsync();

            return apiFacing
                .OrderBy(r => Array.IndexOf(ApiFacingResourceTypeIds, r.ResourceTypeId))
                .ThenBy(r => r.Id)
                .FirstOrDefault()
                ?? await context.Resource
                    .Where(r => r.Name == resourceName)
                    .OrderBy(r => r.Id)
                    .FirstOrDefaultAsync();
        }

        /// <summary>
        /// Annotate and Review on a volume or annotation server imply Read: anyone who can edit annotations
        /// must be able to see the images under them.
        /// </summary>
        public static string[] WithImpliedRead(IEnumerable<string> permissionIds)
        {
            var set = new HashSet<string>(permissionIds ?? Array.Empty<string>());
            if (set.Contains(AnnotationServerPermission.Annotate.Id()) || set.Contains(AnnotationServerPermission.Review.Id()))
                set.Add(AnnotationServerPermission.Read.Id());

            return set
                .OrderBy(p => Array.IndexOf(PermissionRegistry.Ids<AnnotationServerPermission>(), p) is var i && i >= 0 ? i : int.MaxValue)
                .ThenBy(p => p, StringComparer.Ordinal)
                .ToArray();
        }

        /// <summary>
        /// Annotation contexts the user may open, each with the data rights of its annotation server(s).
        /// A context is listed only when the user holds <see cref="AnnotationContextPermission.Access.Id()"/> on it
        /// (directly, through a group, or as a site administrator). The permissions returned for a context are the
        /// Read / Annotate / Review rights on its annotation server(s), with Read implied; a context with no
        /// annotation server (images only) is listed with no rights. Nothing is read from the context itself beyond Access.
        /// </summary>
        public static async Task<Dictionary<long, string[]>> UserAnnotationContextPermissionsAsync(this ApplicationDbContext context, [NotNull] string userId)
        {
            var grants = await context.UserResourcePermissionsByType(userId,
                new[] { nameof(AnnotationContext), nameof(AnnotationServer) });
            return await ContextRightsFromGrantsAsync(context, grants);
        }

        /// <summary>
        /// Same as <see cref="UserAnnotationContextPermissionsAsync"/> for callers without a session: Anonymous group grants only.
        /// </summary>
        public static async Task<Dictionary<long, string[]>> AnonymousVolumePermissionsAsync(this ApplicationDbContext context)
        {
            var grants = await context.UserResourcePermissionsByTypeForAnonymous(
                new[] { nameof(AnnotationContext), nameof(AnnotationServer) });
            return await ContextRightsFromGrantsAsync(context, grants);
        }

        private static async Task<Dictionary<long, string[]>> ContextRightsFromGrantsAsync(ApplicationDbContext context, Dictionary<long, string[]> grants)
        {
            var result = new Dictionary<long, string[]>();
            if (grants.Count == 0)
                return result;

            var accessibleIds = grants
                .Where(g => g.Value.Contains(AnnotationContextPermission.Access.Id()))
                .Select(g => g.Key)
                .ToList();
            if (accessibleIds.Count == 0)
                return result;

            var contexts = await context.AnnotationContexts
                .Where(c => accessibleIds.Contains(c.Id))
                .Select(c => new { c.Id, c.AnnotationServerId })
                .ToListAsync();

            var linkedServers = await context.AnnotationContextServers
                .Where(l => accessibleIds.Contains(l.AnnotationContextId))
                .Select(l => new { l.AnnotationContextId, l.AnnotationServerId })
                .ToListAsync();
            var serversByContext = linkedServers
                .GroupBy(l => l.AnnotationContextId)
                .ToDictionary(g => g.Key, g => g.Select(x => x.AnnotationServerId).ToList());

            foreach (var c in contexts)
            {
                var serverIds = new List<long>();
                if (serversByContext.TryGetValue(c.Id, out var linked))
                    serverIds.AddRange(linked);
                else if (c.AnnotationServerId.HasValue)
                    serverIds.Add(c.AnnotationServerId.Value);

                var rights = serverIds
                    .Distinct()
                    .SelectMany(id => grants.TryGetValue(id, out var perms) ? perms : Array.Empty<string>())
                    .Where(p => PermissionRegistry.Ids<AnnotationServerPermission>().Contains(p));

                result[c.Id] = WithImpliedRead(rights);
            }

            return result;
        }

        /// <summary>
        /// Permissions the user holds on one resource from explicit grants (direct or through a group); no site-admin
        /// shortcut, matching <see cref="UserResourcePermissions(ApplicationDbContext, string, long)"/>. Annotation
        /// servers get Read implied by Annotate or Review. Annotation contexts return only Access: data rights are on
        /// the annotation server and are never merged in from here.
        /// </summary>
        public static async Task<string[]> UserEffectiveResourcePermissionsAsync(this ApplicationDbContext context, [NotNull] string userId, [NotNull] Resource resource)
        {
            var permissions = await (await context.UserResourcePermissions(userId, new List<long> { resource.Id })).Distinct().ToListAsync();

            if (resource.ResourceTypeId == nameof(OrganizationalUnit))
            {
                // Domain Expert reaches down the tree and from the site-defined group, not only from a grant here.
                var domainExpert = OrgUnitPermission.DomainExpert.Id();
                permissions.Remove(domainExpert);
                if ((await context.DomainExpertOrgUnitIdsAsync(userId)).Contains(resource.Id))
                    permissions.Add(domainExpert);
            }

            return resource.ResourceTypeId == nameof(AnnotationServer)
                ? WithImpliedRead(permissions)
                : permissions.ToArray();
        }

        /// <summary>
        /// True when the user holds <paramref name="permissionId"/> on <paramref name="resource"/> (Read implied on
        /// annotation servers). Site administrators are always permitted.
        /// </summary>
        public static async Task<bool> IsUserPermittedEffectiveAsync(this ApplicationDbContext context, [NotNull] Resource resource, string userId, string permissionId)
        {
            if (string.IsNullOrEmpty(userId))
                return false;

            // The Administrator role does not make anyone a Domain Expert.
            if (permissionId != OrgUnitPermission.DomainExpert.Id() &&
                await context.GetUsersInAdminRole().AnyAsync(u => u.Id == userId))
                return true;

            var permissions = await context.UserEffectiveResourcePermissionsAsync(userId, resource);
            return permissions.Contains(permissionId);
        }

        /// <summary>
        /// True when the user may open <paramref name="annotationContext"/>: a site administrator, or holds Access on it.
        /// Org-unit administrators are checked by the caller.
        /// </summary>
        public static async Task<bool> UserHasContextAccessAsync(this ApplicationDbContext context, [NotNull] string userId, [NotNull] Resource annotationContext)
        {
            if (string.IsNullOrEmpty(userId))
                return false;

            if (await context.GetUsersInAdminRole().AnyAsync(u => u.Id == userId))
                return true;

            var permissions = await context.UserEffectiveResourcePermissionsAsync(userId, annotationContext);
            return permissions.Contains(AnnotationContextPermission.Access.Id());
        }

        public static async Task<bool> IsUserPermitted(this ApplicationDbContext context, long ResourceId, string UserId, string PermissionId)
        {
            if (await context.GetUsersInAdminRole().AnyAsync(u => u.Id == UserId))
                return true;

            var permitted_users = from user in context.Users
                join permit in context.GrantedUserPermissions on user.Id equals permit.UserId
                where permit.PermissionId == PermissionId && permit.ResourceId == ResourceId && permit.UserId == UserId
                select user;

            if (await permitted_users.AnyAsync())
                return true;

            var group_memberships = await context.RecursiveMemberOfGroups(UserId);

            var permitted_groups = from g in group_memberships
                join ggp in context.GrantedGroupPermissions on g.Id equals ggp.GroupId
                where ggp.PermissionId == PermissionId && ggp.ResourceId == ResourceId
                select ggp.GroupId;

            var intersection = permitted_groups.Intersect(group_memberships.Select(g => g.Id));

            return intersection.Any();
        }

        

        /// <summary>
        /// Returns all PermissionIds the user has for the specified resource
        /// </summary>
        /// <param name="context"></param>
        /// <param name="ResourceId"></param>
        /// <param name="userId"></param>
        /// <returns></returns>
        public static async Task<Dictionary<long, string[]>> UserResourcePermissionsByType(this ApplicationDbContext context, [NotNull] string userId, [NotNull] string[] resourceTypeIds = null)
        {
            if (resourceTypeIds == null || resourceTypeIds.Length == 0)
            {
                return new Dictionary<long, string[]>();
            }

            var granted = await GrantedResourcePermissionsByTypeAsync(context, userId, resourceTypeIds);
            if (resourceTypeIds.Contains(nameof(OrganizationalUnit)))
                await ApplyDomainExpertAsync(context, userId, granted);
            return granted;
        }

        /// <summary>
        /// Replaces every Domain Expert entry in <paramref name="permissions"/> (resource Id -> permission ids) with the
        /// units <see cref="DomainExpertOrgUnitIdsAsync"/> returns: it covers sub-units and is never implied by the
        /// Administrator role, so the plain grant lookup (which gives administrators every permission) can't be used.
        /// </summary>
        private static async Task ApplyDomainExpertAsync(ApplicationDbContext context, string userId, Dictionary<long, string[]> permissions)
        {
            var domainExpert = OrgUnitPermission.DomainExpert.Id();
            foreach (var id in permissions.Keys.ToList())
            {
                if (permissions[id].Contains(domainExpert))
                    permissions[id] = permissions[id].Where(p => p != domainExpert).ToArray();
            }

            foreach (var unitId in await context.DomainExpertOrgUnitIdsAsync(userId))
            {
                permissions[unitId] = permissions.TryGetValue(unitId, out var held)
                    ? held.Append(domainExpert).ToArray()
                    : new[] { domainExpert };
            }

            foreach (var id in permissions.Where(kvp => kvp.Value.Length == 0).Select(kvp => kvp.Key).ToList())
                permissions.Remove(id);
        }

        /// <summary>
        /// The accounts a review-site question can be assigned to: every account that can sign in, which needs a
        /// confirmed email (IdentityPolicy RequireConfirmedEmail), ordered by <see cref="ListOrder.ByPerson"/>.
        /// </summary>
        public static async Task<List<ApplicationUser>> ReviewPeopleAsync(this ApplicationDbContext context) =>
            (await context.Users.AsNoTracking().Where(u => u.EmailConfirmed).ToListAsync()).ByPerson().ToList();

        /// <summary>
        /// Whether the user is a site-wide Domain Expert (a member of the site-defined group), and the names of the
        /// annotation contexts owned by the units in <see cref="DomainExpertOrgUnitIdsAsync"/>, sorted. A name that is
        /// also used by a context outside those units is left out: the caller knows a volume by its name only.
        /// </summary>
        public static async Task<(bool SiteWide, List<string> Volumes)> DomainExpertVolumesAsync(this ApplicationDbContext context, string userId)
        {
            // An unknown id stops here, before any group that covers everyone could count for it.
            if (string.IsNullOrEmpty(userId) || !await context.Users.AnyAsync(u => u.Id == userId))
                return (false, new List<string>());

            var siteWide = (await context.RecursiveMemberOfGroups(userId)).Any(g => g.Id == Special.Groups.DomainExperts.Id);
            var units = await context.DomainExpertOrgUnitIdsAsync(userId);

            var volumes = (await context.AnnotationContexts.AsNoTracking()
                    .Select(c => new { c.Name, c.ParentID })
                    .ToListAsync())
                .GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.All(c => c.ParentID.HasValue && units.Contains(c.ParentID.Value)))
                .Select(g => g.Key)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            return (siteWide, volumes);
        }

        /// <summary>
        /// The organizational units on which the user is a Domain Expert: every unit for a member of the site-defined
        /// Domain Experts group (directly or through a nested group); otherwise each unit the user, or a group they
        /// belong to, was granted Domain Expert on, with every unit below it. The Administrator role alone confers
        /// nothing here.
        /// </summary>
        public static async Task<HashSet<long>> DomainExpertOrgUnitIdsAsync(this ApplicationDbContext context, string userId)
        {
            var result = new HashSet<long>();
            if (string.IsNullOrEmpty(userId))
                return result;

            var units = await context.Resource.AsNoTracking()
                .Where(r => r.ResourceTypeId == nameof(OrganizationalUnit))
                .Select(r => new { r.Id, r.ParentID })
                .ToListAsync();

            var groupIds = (await context.RecursiveMemberOfGroups(userId)).Select(g => g.Id).ToHashSet();
            if (groupIds.Contains(Special.Groups.DomainExperts.Id))
                return units.Select(u => u.Id).ToHashSet();

            var permissionId = OrgUnitPermission.DomainExpert.Id();
            var grantedUnits = await context.GrantedUserPermissions
                .Where(p => p.UserId == userId && p.PermissionId == permissionId)
                .Select(p => p.ResourceId)
                .ToListAsync();
            grantedUnits.AddRange(await context.GrantedGroupPermissions
                .Where(p => groupIds.Contains(p.GroupId) && p.PermissionId == permissionId)
                .Select(p => p.ResourceId)
                .ToListAsync());

            var unitIds = units.Select(u => u.Id).ToHashSet();
            var children = units.Where(u => u.ParentID.HasValue).ToLookup(u => u.ParentID.Value, u => u.Id);
            var pending = new Stack<long>(grantedUnits.Where(unitIds.Contains));
            while (pending.Count > 0)
            {
                var id = pending.Pop();
                if (result.Add(id))
                {
                    foreach (var child in children[id])
                        pending.Push(child);
                }
            }

            return result;
        }

        /// <summary>Resource Id -> permission ids from grants (administrators: every permission of each type).</summary>
        private static async Task<Dictionary<long, string[]>> GrantedResourcePermissionsByTypeAsync(ApplicationDbContext context, string userId, string[] resourceTypeIds)
        {
            // Site administrators have full access to all resources of the requested types.
            if (await context.GetUsersInAdminRole().AnyAsync(u => u.Id == userId))
            {
                // Grouped after loading: a GroupBy that ends the query has no translation.
                var permissionsByType = (await context.Permissions
                    .Where(p => resourceTypeIds.Contains(p.ResourceTypeId))
                    .Select(p => new { p.ResourceTypeId, p.PermissionId })
                    .ToListAsync())
                    .GroupBy(p => p.ResourceTypeId)
                    .ToDictionary(g => g.Key, g => g.Select(p => p.PermissionId).ToArray());

                var resources = await context.Resource
                    .Where(r => resourceTypeIds.Contains(r.ResourceTypeId))
                    .Select(r => new { r.Id, r.ResourceTypeId })
                    .ToListAsync();

                return resources
                    .Where(r => permissionsByType.ContainsKey(r.ResourceTypeId))
                    .ToDictionary(
                        r => r.Id,
                        r => permissionsByType[r.ResourceTypeId]);
            }

            var user_permissions = from gup in context.GrantedUserPermissions.Include(nameof(GrantedGroupPermission.Resource))
                where gup.UserId == userId
                select new { gup.ResourceId, gup.Resource.Name, gup.PermissionId, gup.Resource.ResourceTypeId};
            
            var group_memberships = (await context.RecursiveMemberOfGroups(userId)).Select(g => g.Id).ToList();
             
            var group_permissions = from ggp in context.GrantedGroupPermissions.Include(nameof(GrantedGroupPermission.Resource))
                where group_memberships.Contains(ggp.GroupId)
                select new { ggp.ResourceId, ggp.Resource.Name, ggp.PermissionId, ggp.Resource.ResourceTypeId };

            var upl = await user_permissions.ToListAsync();
            var gpl = await group_permissions.ToListAsync();

            var permissions = upl.Union(gpl);
            permissions = permissions.Where(p => resourceTypeIds.Contains(p.ResourceTypeId)); 

            var result = permissions.GroupBy(p => p.ResourceId, p => p.PermissionId).ToDictionary(d => d.Key, d => d.Distinct().ToArray());

                //var result = new SortedSet<string>(user_permissions);
//            result.UnionWith(group_permissions);

            return result;
        }

        public static Task<IQueryable<string>> UserResourcePermissions(this ApplicationDbContext context,
            [NotNull] string UserId, [NotNull] long ResourceId)
        {
            return context.UserResourcePermissions(UserId, new long[] { ResourceId });
        }

        /// <summary>
        /// Returns all PermissionIds the user has for the specified resource
        /// </summary>
        /// <param name="context"></param>
        /// <param name="ResourceIds"></param>
        /// <param name="UserId"></param>
        /// <returns></returns>
        public static async Task<IQueryable<string>> UserResourcePermissions(this ApplicationDbContext context, [NotNull] string UserId, [NotNull] ICollection<long> ResourceIds)
        {
            var resources = (from r in context.Resource where ResourceIds.Contains(r.Id) select r);

            var user_permissions = from gup in context.GrantedUserPermissions   
                                    join r in resources on gup.ResourceId equals r.Id
                                    where gup.UserId == UserId
                                   select new { gup.ResourceId, gup.Resource.Name, gup.PermissionId, gup.Resource.ResourceTypeId };
             
            var group_memberships = (await context.RecursiveMemberOfGroups(UserId)).Select(g => g.Id);

            var resource_group_permissions = (from ggp in context.GrantedGroupPermissions
                                                join r in resources on ggp.ResourceId equals r.Id
                                                select ggp);

            var group_permissions = resource_group_permissions.Where(rgp => group_memberships.Contains(rgp.GroupId)).Select(rgp => new { rgp.ResourceId, rgp.Resource.Name, rgp.PermissionId, rgp.Resource.ResourceTypeId});

            /*
            var upl = await user_permissions.ToListAsync();
            var gpl = await group_permissions.ToListAsync();

            var permissions = upl.Union(gpl);
            */

            var permissions = user_permissions.Union(group_permissions);
             
            return permissions.Select(p => p.PermissionId);
        }

        /// <summary>
        /// The users <see cref="IsUserPermitted"/> permits for this grant, site administrators aside: users granted it
        /// directly, and every user in a granted group or in any group nested inside one, at any depth. A grant to
        /// Anonymous permits every user, because every user is a virtual member of Anonymous.
        /// </summary>
        public static async Task<IQueryable<ApplicationUser>> GetPermittedUsersAsync(this ApplicationDbContext context, long ResourceId, string PermissionId)
        {
            var grantedGroupIds = await context.GrantedGroupPermissions
                .Where(ggp => ggp.PermissionId == PermissionId && ggp.ResourceId == ResourceId)
                .Select(ggp => ggp.GroupId)
                .ToListAsync();

            if (grantedGroupIds.Contains(Special.Groups.Anonymous.Id))
                return context.Users;

            var userIds = new HashSet<string>(await context.GrantedUserPermissions
                .Where(gup => gup.PermissionId == PermissionId && gup.ResourceId == ResourceId)
                .Select(gup => gup.UserId)
                .ToListAsync());

            var groupIds = await context.GroupsAndNestedGroupIdsAsync(grantedGroupIds);
            userIds.UnionWith(await context.UserToGroupAssignments
                .Where(uga => groupIds.Contains(uga.GroupId))
                .Select(uga => uga.UserId)
                .ToListAsync());

            return context.Users.Where(u => userIds.Contains(u.Id));
        }

        public static IQueryable<ApplicationUser> GetPermittedUsers(this ApplicationDbContext context, long ResourceId, string PermissionId)
        {
            return context.GetPermittedUsersAsync(ResourceId, PermissionId).GetAwaiter().GetResult();
        }
         
        public static IQueryable<ApplicationUser> GetGroupAccessManagers(this ApplicationDbContext context, IEnumerable<long> ResourceIds, string PermissionId)
        {
            return context.GetPermittedUsers(ResourceIds, GroupPermission.AccessManager.Id());
        }

        /// <summary>
        /// Returns the set of users that have the permission in every single one of the passed resources
        /// </summary>
        /// <param name="context"></param>
        /// <param name="ResourceIds"></param>
        /// <param name="PermissionId"></param>
        /// <returns></returns>
        public static IQueryable<ApplicationUser> GetPermittedUsers(this ApplicationDbContext context, IEnumerable<long> ResourceIds, string PermissionId)
        {
            var permissionsByResource = ResourceIds.Select(resId => context.GetPermittedUsers(resId, PermissionId)).ToList();

            if (permissionsByResource.Any() == false)
                return Array.Empty<ApplicationUser>().AsQueryable();

            var intersection = permissionsByResource.First();
            permissionsByResource.RemoveAt(0);

            while(permissionsByResource.Any())
            {
                intersection = intersection.Intersect(permissionsByResource[0]);
                permissionsByResource.RemoveAt(0);
            }

            return intersection;
        }

        /*
       var AdminRole = context.Roles.FirstOrDefault(r => r.Name == Special.Roles.Admin);
       if (AdminRole == null)
           return new List<ApplicationUser>().AsQueryable(); 

       var AdminUserIds = context.UserRoles.Where(ur => ur.RoleId == AdminRole.Id).Select(ur => ur.UserId);

       //For the startup case, if we only have one user in the database and nobody in the admin role then that single user is the admin
       if(AdminUserIds.Count() == 0 && context.Users.Count() == 1)
       {
           return context.Users;
       }

       return context.Users.Where(u => AdminUserIds.Contains(u.Id));

   } */

   
       /// <summary>
       /// Return a dictionary of admin users for groups
       /// </summary>
       /// <param name="OrgIds"></param>
       /// <param name="context"></param>
       /// <returns></returns>
       public static async Task<Dictionary<long, List<ApplicationUser>>> GetOrganizationAdminMapAsync(this ApplicationDbContext context, string PermissionId)
       {
            Dictionary<long, List<ApplicationUser>> result = new Dictionary<long, List<ApplicationUser>>();
           // Materialize the ids first: each lookup runs its own queries, which cannot share an open reader.
           foreach(var orgId in await context.OrgUnit.Select(o => o.Id).ToListAsync())
           {
                result[orgId] = await (await context.GetPermittedUsersAsync(orgId, PermissionId)).ToListAsync();
           }

            return result;
       }

       public static Dictionary<long, List<ApplicationUser>> GetOrganizationAdminMap(this ApplicationDbContext context, string PermissionId)
       {
           return context.GetOrganizationAdminMapAsync(PermissionId).GetAwaiter().GetResult();
       }

        /// <summary>
        /// Returns all groups the user belongs to, as well as all groups those are a part of recursivelyfs
        /// </summary>
        /// <param name="UserId"></param>
        /// <returns></returns>
        public static async Task<IEnumerable<Group>> RecursiveMemberOfGroups(this ApplicationDbContext context, string userId)
        {
            var Results = await context.UserToGroupAssignments
                .Where(uga => uga.UserId == userId)
                .Select(uga => uga.Group)
                .ToListAsync();

            // Add every group our direct groups are nested in, at any depth
            Results.AddRange(await context.ContainerGroupsAsync(Results.Select(g => g.Id)));

            // Every user is considered a member of the Anonymous group (virtual membership)
            var anonymousGroup = await context.Group.FindAsync(Special.Groups.Anonymous.Id);
            if (anonymousGroup != null && !Results.Any(g => g.Id == Special.Groups.Anonymous.Id))
            {
                Results.Add(anonymousGroup);
            }

            return Results.Distinct();
        }

        /// <summary>
        /// Returns permissions for the Anonymous group only (for unauthenticated callers).
        /// Same dictionary shape as UserResourcePermissionsByType: resource Id -> permission ids.
        /// </summary>
        public static async Task<Dictionary<long, string[]>> UserResourcePermissionsByTypeForAnonymous(this ApplicationDbContext context, [NotNull] string[] resourceTypeIds)
        {
            if (resourceTypeIds == null || !resourceTypeIds.Any())
            {
                return new Dictionary<long, string[]>();
            }

            var group_permissions = await context.GrantedGroupPermissions
                .Include(ggp => ggp.Resource)
                .Where(ggp => ggp.GroupId == Special.Groups.Anonymous.Id && resourceTypeIds.Contains(ggp.Resource.ResourceTypeId))
                .Select(ggp => new { ggp.ResourceId, ggp.Resource.Name, ggp.PermissionId, ggp.Resource.ResourceTypeId })
                .ToListAsync();

            var result = group_permissions
                .GroupBy(p => p.ResourceId, p => p.PermissionId)
                .ToDictionary(d => d.Key, d => d.ToArray());

            return result;
        }

        /// <summary>
        /// Recursively returns all groups the passed GroupId belongs to
        /// </summary> 
        /// <param name="groupId">Group we are returning membership info for</param>
        /// <param name="includePassedGroup">True if the passed GroupId should appear in the result set, false if it should not.  Default true</param>
        /// <returns></returns>
        public static async Task<List<Group>> RecursiveMemberOfGroups(this ApplicationDbContext context, long groupId, bool includePassedGroup = true)
        {
            var Results = await context.ContainerGroupsAsync(new[] { groupId });

            if (includePassedGroup)
                Results.Insert(0, await context.Group.FindAsync(groupId));

            return Results;
        }

        /// <summary>
        /// Recursively returns all groups the passed GroupIds belong to
        /// </summary> 
        /// <param name="groupId">Group we are returning membership info for</param>
        /// <param name="includePassedGroup">True if the passed GroupId should appear in the result set, false if it should not.  Default true</param>
        /// <returns></returns>
        public static async Task<List<Group>> RecursiveMemberOfGroups(this ApplicationDbContext context, IEnumerable<long> groupIds, bool includePassedGroups = true)
        {
            var Results = await context.ContainerGroupsAsync(groupIds);

            if (includePassedGroups)
                Results.AddRange(context.Group.Where(g => groupIds.Contains(g.Id)));

            return Results;
        }

        /// <summary>
        /// Every group the passed groups are nested in, at any depth, each once, one query per level. A nesting cycle
        /// ends the walk; the passed groups themselves are never returned.
        /// </summary>
        private static async Task<List<Group>> ContainerGroupsAsync(this ApplicationDbContext context, IEnumerable<long> groupIds)
        {
            var seen = new HashSet<long>(groupIds);
            var frontier = seen.ToList();
            var results = new List<Group>();
            while (frontier.Count > 0)
            {
                var containers = await context.GroupToGroupAssignments
                    .Where(gga => frontier.Contains(gga.MemberGroupId))
                    .Select(gga => gga.Container)
                    .ToListAsync();

                frontier = new List<long>();
                foreach (var container in containers.Where(c => seen.Add(c.Id)))
                {
                    results.Add(container);
                    frontier.Add(container.Id);
                }
            }

            return results;
        }

        /// <summary>
        /// The passed groups and every group nested inside them, at any depth, each once, one query per level: the
        /// downward counterpart of <see cref="ContainerGroupsAsync"/>. A nesting cycle ends the walk.
        /// </summary>
        private static async Task<HashSet<long>> GroupsAndNestedGroupIdsAsync(this ApplicationDbContext context, IEnumerable<long> groupIds)
        {
            var seen = new HashSet<long>(groupIds);
            var frontier = seen.ToList();
            while (frontier.Count > 0)
            {
                var members = await context.GroupToGroupAssignments
                    .Where(gga => frontier.Contains(gga.ContainerGroupId))
                    .Select(gga => gga.MemberGroupId)
                    .ToListAsync();

                frontier = members.Where(seen.Add).ToList();
            }

            return seen;
        }

        /// <summary>
        /// Returns all groups the user belongs to, as well as all groups those are a part of recursivelyfs
        /// </summary>
        /// <param name="UserId"></param>
        /// <returns></returns>
        public static async Task<IEnumerable<Resource>> RecursiveChildrenOfOrg(this ApplicationDbContext context, long Id)
        {
            var ou = await context.OrgUnit
                .Include(o => o.Children)
                .FirstOrDefaultAsync(o => o.Id == Id);

            List<Resource> output = new List<Resource>();
            List<Resource> children = new List<Resource>();

            if (ou == null || ou.Children == null)
                return Array.Empty<Resource>();
            else
                output.AddRange(ou.Children);

            foreach(var child in ou.Children.Where(c => c.ResourceTypeId == nameof(OrganizationalUnit)))
            {
                output.AddRange(await context.RecursiveChildrenOfOrg(child.Id));
            }

            return output.Distinct();
        }

        /// <summary>
        /// Returns all groups the user belongs to, as well as all groups those are a part of recursivelyfs
        /// </summary>
        /// <param name="UserId"></param>
        /// <returns></returns>
        public static async Task<IEnumerable<OrganizationalUnit>> RecursiveParentsOfOrg(this ApplicationDbContext context, long Id)
        {
            var ou = await context.OrgUnit
                .Include(o => o.Parent)
                .FirstOrDefaultAsync(o => o.Id == Id);

            List<OrganizationalUnit> parents = new List<OrganizationalUnit>();
            if (ou == null)
                return parents;

            while (ou.ParentID.HasValue)
            {
                var parent = await context.OrgUnit
                    .Include(o => o.Parent)
                    .FirstOrDefaultAsync(o => o.Id == ou.ParentID.Value);

                if (parent == null)
                    break;

                parents.Add(parent);
                ou = parent;
            }

            return parents;
        }

        /// <summary>
        /// True when another resource of the same type already uses <paramref name="name"/>.
        /// Used to keep Duende ApiResource names unique for Volume/SegmentationService.
        /// </summary>
        public static bool IsResourceNameTaken(this ApplicationDbContext context, string name, string resourceTypeId, long? excludeId = null)
        {
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(resourceTypeId))
            {
                return false;
            }

            var query = context.Resource.Where(r =>
                r.ResourceTypeId == resourceTypeId &&
                r.Name == name);

            if (excludeId.HasValue)
            {
                query = query.Where(r => r.Id != excludeId.Value);
            }

            return query.Any();
        }
    }
}
