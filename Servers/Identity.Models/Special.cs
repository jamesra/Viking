namespace Viking.Identity.Models
{
    public readonly struct GroupInfo
    {
        public GroupInfo(long id, string name)
        {
            Name = name;
            Id = id;
        }

        public readonly string Name;
        public readonly long Id;

        public static implicit operator long(GroupInfo gi) => gi.Id;
        public static implicit operator string(GroupInfo gi) => gi.Name;
    }

    public static class Special
    {
        public static class Roles
        {
            public const string Admin = "Administrator";
            public const string AdminId = "cdf2b676-7edc-4d96-9ebb-8d1968734482";

            /// <summary>
            /// An individual the AI can turn to for expert guidance in their organization; Domain Experts may respond
            /// to the AI's questions on the review site, which admits only users with this role (review q001382).
            /// Administrators assign it on the management site's User Role Assignments page, like any role. It is
            /// sent to the review-kit client as a <c>role</c> claim with this exact value through the <c>roles</c>
            /// identity scope. Administrators do not get it implicitly. The role row keeps its Id through the renames
            /// "Review" → "AI Authority Figure" → "Domain Expert" (migrations RenameReviewRoleToAIAuthorityFigure and
            /// RenameAIAuthorityFigureToDomainExpert), so assignments stay.
            /// </summary>
            public const string DomainExpert = "Domain Expert";

            /// <summary>What <see cref="DomainExpert"/> means, shown under its column on User Role Assignments.</summary>
            public const string DomainExpertDescription =
                "An individual the AI can turn to for expert guidance in their organization. Domain Experts have the " +
                "right to respond to the AI's questions on the review site.";
            // Note: AdminPasswordHash, SecurityStamp, and ConcurrencyStamp removed - 
            // admin user is created dynamically on first login, not seeded statically
        }

        public static class Groups
        {
            public static GroupInfo Everyone = new GroupInfo(-1, "Everyone");
            public static GroupInfo Anonymous = new GroupInfo(-2, "Anonymous");

            /// <summary>
            /// Site-wide domain experts (James, 2026-12-14): its members hold the Domain Expert permission on every
            /// organizational unit. Stored membership, edited only by site Administrators; the group can't be renamed,
            /// moved under an organizational unit or deleted, so no unit administrator can make themselves a member.
            /// </summary>
            public static GroupInfo DomainExperts = new GroupInfo(-3, "Domain Experts");

            /// <summary>
            /// Everyone in the site Administrator role, shown as a group (James, 2026-12-14). Membership is derived from
            /// the role, never stored, and the group can't be edited, granted permissions or nested: the role alone
            /// confers administration.
            /// </summary>
            public static GroupInfo Administrators = new GroupInfo(-4, "Administrators");

            /// <summary>
            /// Groups the site defines (negative Ids): listed under "Site Defined", never renamed, re-parented or deleted.
            /// </summary>
            public static bool IsSiteDefined(long groupId) => groupId < 0;

            /// <summary>
            /// The group in which volume registration (the capture-watcher client) records the organizational units it
            /// created. Its members are units, not people, and grant nothing; it only lets registration add volumes to
            /// them. Listed under "Software", shown to site Administrators only. Found by name.
            /// </summary>
            public const string RegisteredUnitsName = "Units created by volume registration";

            /// <summary>True for groups that software keeps (<see cref="RegisteredUnitsName"/>).</summary>
            public static bool IsSoftware(string groupName) => groupName == RegisteredUnitsName;
        }

        public static class ResourceTypes
        {
            /// <summary>
            /// Resource types that become Duende ApiResources with {Name}.{Permission} scopes.
            /// Order is the preference when one name matches several types: the annotation server
            /// that holds the grants wins over an annotation context that points at it.
            /// </summary>
            public static readonly string[] ApiFacing =
            {
                nameof(Models.AnnotationServer),
                nameof(Models.AnnotationContext),
                nameof(Models.SegmentationService)
            };
        }
    }
}
