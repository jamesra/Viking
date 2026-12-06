namespace Viking.Identity.Server.Extensions.Services
{
    /// <summary>One group a user belongs to, from <see cref="IPermissionService.GetUserGroupsAsync"/>.</summary>
    public class UserGroupMembership
    {
        /// <summary>The group's resource id: its stable key (group names are not unique).</summary>
        public long Id { get; set; }

        /// <summary>The group's name.</summary>
        public string Name { get; set; }

        /// <summary>True when the user is assigned to this group itself, false when reached only through nesting.</summary>
        public bool Direct { get; set; }
    }
}
