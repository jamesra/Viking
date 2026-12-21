using System.Collections.Generic;
using Viking.Identity.Models;

namespace Viking.Identity.Server.WebManagement.Models.UserViewModels
{
    public class GrantedResourcePermissionsViewModel
    {
        public Resource Group;

        /// <summary>
        /// Permissions the group
        /// </summary>
        public IList<ResourceTypePermission> AvailablePermissions;

        public ICollection<GrantedGroupPermission> HasPermissions { get; } = new List<GrantedGroupPermission>();

        public ICollection<GrantedGroupPermission> GroupsWithPermissions { get; } = new List<GrantedGroupPermission>();

        public ICollection<GrantedUserPermission> UsersWithPermissions { get; } = new List<GrantedUserPermission>();
    }

    public class UsersGrantedResourcePermissionsViewModel
    {
        public Resource Group;

        /// <summary>
        /// Permissions the group
        /// </summary>
        public IList<ResourceTypePermission> AvailablePermissions;

        public ICollection<GrantedUserPermission> HasPermissions { get; } = new List<GrantedUserPermission>();
          
        public ICollection<GrantedUserPermission> UsersWithPermissions { get; } = new List<GrantedUserPermission>();
    }

    public class GroupsGrantedResourcePermissionsViewModel
    {
        public Resource Group;

        /// <summary>
        /// Permissions the group
        /// </summary>
        public IList<ResourceTypePermission> AvailablePermissions;

        public ICollection<GrantedGroupPermission> HasPermissions { get; } = new List<GrantedGroupPermission>();

        public ICollection<GrantedGroupPermission> GroupsWithPermissions { get; } = new List<GrantedGroupPermission>();
         
    }
}
