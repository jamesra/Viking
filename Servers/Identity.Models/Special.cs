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

            //public const long AdminId = -2;
            //public const string Admin = "Administrators";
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
