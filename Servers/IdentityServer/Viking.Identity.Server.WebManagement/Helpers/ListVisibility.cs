using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Viking.Identity.Models;
using Viking.Identity.Server.Authorization;

namespace Viking.Identity.Server.WebManagement.Helpers
{
    /// <summary>
    /// Which groups and organizations a user may see on their list pages. The Groups and Organizations controllers
    /// and the search use these, so the search never shows a name the list page hides. The other resource types use
    /// <see cref="ResourceVisibilityExtensions.FilterAccessibleResourcesAsync"/>.
    /// </summary>
    public static class ListVisibility
    {
        /// <summary>Site administrators, the group's access managers and its organization's administrators.</summary>
        public static async Task<bool> CanAdministerGroupAsync(IAuthorizationService authorization, ClaimsPrincipal user, Group group)
        {
            if (group == null)
                return false;
            if (user.IsInRole(Special.Roles.Admin))
                return true;
            return await authorization.IsGroupAccessManagerAsync(user, group)
                || await authorization.IsParentOrgUnitAdminAsync(user, group);
        }

        /// <summary>The groups the Groups list shows: those the user administers, without the top-level software
        /// groups, which are bookkeeping for site administrators only.</summary>
        public static async Task<List<Group>> VisibleGroupsAsync(IAuthorizationService authorization, ClaimsPrincipal user, IEnumerable<Group> groups)
        {
            var isSiteAdmin = user.IsInRole(Special.Roles.Admin);
            var visible = new List<Group>();
            foreach (var group in groups)
            {
                if (Special.Groups.IsSoftware(group.Name) && group.ParentID == null && !isSiteAdmin)
                    continue;
                if (await CanAdministerGroupAsync(authorization, user, group))
                    visible.Add(group);
            }

            return visible;
        }

        /// <summary>Site administrators and the organization's administrators.</summary>
        public static async Task<bool> CanAdministerOrgUnitAsync(IAuthorizationService authorization, ClaimsPrincipal user, OrganizationalUnit orgUnit)
        {
            if (orgUnit == null)
                return false;
            if (user.IsInRole(Special.Roles.Admin))
                return true;
            return await authorization.IsOrgUnitAdminAsync(user, orgUnit);
        }

        /// <summary>The organizations the Organizations list shows: those the user administers.</summary>
        public static async Task<List<OrganizationalUnit>> VisibleOrganizationsAsync(IAuthorizationService authorization, ClaimsPrincipal user, IEnumerable<OrganizationalUnit> orgs)
        {
            var visible = new List<OrganizationalUnit>();
            foreach (var org in orgs)
            {
                if (await CanAdministerOrgUnitAsync(authorization, user, org))
                    visible.Add(org);
            }

            return visible;
        }
    }
}
