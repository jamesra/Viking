using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Viking.Identity.Data;
using Viking.Identity.Models;

namespace Viking.Identity.Server.WebManagement.Models.UserViewModels
{
    /// <summary>One permission held on one resource, granted directly or through one group.</summary>
    public class PermissionHeldRow
    {
        public long ResourceId { get; set; }
        public string ResourceName { get; set; }
        public string ResourceTypeId { get; set; }
        public string PermissionId { get; set; }

        /// <summary>The group the permission comes through; null when it is granted directly.</summary>
        public long? GroupId { get; set; }
        public string GroupName { get; set; }

        public bool IsDirect => GroupId == null;
        public string TypeName => PermissionsEditViewModel.TypeDisplayName(ResourceTypeId);
        public string DetailsController => PermissionsEditViewModel.DetailsControllerFor(ResourceTypeId);
    }

    /// <summary>
    /// "Permissions held" on the user and group pages: every grant the user or group holds, directly and through the
    /// groups it is in (nested groups included; for a user also the virtual Anonymous group, as when its token is
    /// built). Rows by resource type, resource name, then permission rank.
    /// </summary>
    public class PermissionsHeldViewModel
    {
        public List<PermissionHeldRow> Rows { get; set; } = [];

        /// <summary>User whose direct grants get a Revoke button; null when nothing can be revoked from the list.</summary>
        public string RevokeUserId { get; set; }

        /// <summary>Wording for the subject, "this user" or "this group".</summary>
        public string Subject { get; set; }

        public static async Task<PermissionsHeldViewModel> ForUserAsync(ApplicationDbContext context, string userId)
        {
            var direct = await context.GrantedUserPermissions.AsNoTracking()
                .Where(g => g.UserId == userId)
                .Select(g => new PermissionHeldRow { ResourceId = g.ResourceId, ResourceName = g.Resource.Name, ResourceTypeId = g.Resource.ResourceTypeId, PermissionId = g.PermissionId })
                .ToListAsync();

            var groups = (await context.RecursiveMemberOfGroups(userId)).Where(g => g != null).DistinctBy(g => g.Id).ToList();
            return new PermissionsHeldViewModel { Rows = Ordered(direct.Concat(await ThroughGroupsAsync(context, groups))), Subject = "this user" };
        }

        public static async Task<PermissionsHeldViewModel> ForGroupAsync(ApplicationDbContext context, long groupId)
        {
            var direct = await context.GrantedGroupPermissions.AsNoTracking()
                .Where(g => g.GroupId == groupId)
                .Select(g => new PermissionHeldRow { ResourceId = g.ResourceId, ResourceName = g.Resource.Name, ResourceTypeId = g.Resource.ResourceTypeId, PermissionId = g.PermissionId })
                .ToListAsync();

            // Groups this group is nested in, at any depth: their grants reach its members too.
            var containers = (await context.RecursiveMemberOfGroups(groupId, false)).Where(g => g != null).DistinctBy(g => g.Id).ToList();
            return new PermissionsHeldViewModel { Rows = Ordered(direct.Concat(await ThroughGroupsAsync(context, containers))), Subject = "this group" };
        }

        private static async Task<List<PermissionHeldRow>> ThroughGroupsAsync(ApplicationDbContext context, List<Group> groups)
        {
            var groupIds = groups.Select(g => g.Id).ToList();
            var groupNames = groups.ToDictionary(g => g.Id, g => g.Name);
            return (await context.GrantedGroupPermissions.AsNoTracking()
                    .Where(g => groupIds.Contains(g.GroupId))
                    .Select(g => new { g.ResourceId, g.Resource.Name, g.Resource.ResourceTypeId, g.PermissionId, g.GroupId })
                    .ToListAsync())
                .Select(g => new PermissionHeldRow
                {
                    ResourceId = g.ResourceId,
                    ResourceName = g.Name,
                    ResourceTypeId = g.ResourceTypeId,
                    PermissionId = g.PermissionId,
                    GroupId = g.GroupId,
                    GroupName = groupNames[g.GroupId]
                })
                .ToList();
        }

        private static List<PermissionHeldRow> Ordered(IEnumerable<PermissionHeldRow> rows) =>
            rows.OrderBy(r => r.TypeName, ListOrder.Names)
                .ThenBy(r => r.ResourceName, ListOrder.Names)
                .ThenBy(r => r.ResourceId)
                .ThenBy(r => ListOrder.PermissionRank(r.ResourceTypeId, r.PermissionId))
                .ThenBy(r => r.PermissionId, ListOrder.Names)
                .ThenBy(r => r.IsDirect ? 0 : 1)
                .ThenBy(r => r.GroupName, ListOrder.Names)
                .ToList();
    }
}
