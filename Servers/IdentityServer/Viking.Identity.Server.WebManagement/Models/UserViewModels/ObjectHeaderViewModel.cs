using Viking.Identity.Models;

namespace Viking.Identity.Server.WebManagement.Models.UserViewModels
{
    /// <summary>
    /// The header every object Details page shows (Views/Shared/_ObjectHeader.cshtml): the type and name, the
    /// Organization link, and the Permissions, Edit, Delete and Back to list buttons. The page decides each Can* flag
    /// with the same check the matching action uses.
    /// </summary>
    public class ObjectHeaderViewModel
    {
        /// <summary>Glossary name of the type, e.g. "Annotated Volume".</summary>
        public string TypeName { get; set; }

        public string Name { get; set; }

        /// <summary>Shown after the name in muted text (a user's user name), or null.</summary>
        public string Subtitle { get; set; }

        /// <summary>Bootstrap icon classes for the heading.</summary>
        public string Icon { get; set; }

        /// <summary>Controller of the object's own pages (Edit, Delete, Index).</summary>
        public string Controller { get; set; }

        /// <summary>Route id of the object: a resource id, or a user's string id.</summary>
        public string Id { get; set; }

        /// <summary>Name of the list page, as in "Back to Groups".</summary>
        public string ListName { get; set; }

        /// <summary>The object's organization, or null when it has none.</summary>
        public OrganizationalUnit Organization { get; set; }

        /// <summary>A badge after the name (e.g. "Site Defined"), or null.</summary>
        public string Badge { get; set; }

        public string BadgeTitle { get; set; }

        public bool CanEditPermissions { get; set; }

        public bool CanEdit { get; set; }

        public bool CanDelete { get; set; }

        /// <summary>
        /// True for annotation servers: the Volume Catalog Sync creates and removes them, so the header shows that
        /// note and a Help link instead of Delete.
        /// </summary>
        public bool RemovedByCatalogSync { get; set; }

        /// <summary>The header of a resource's page, with type, name, organization and links filled in.</summary>
        public static ObjectHeaderViewModel For(Resource resource, bool canEditPermissions, bool canEdit, bool canDelete)
        {
            var controller = PermissionsEditViewModel.DetailsControllerFor(resource.ResourceTypeId);
            return new ObjectHeaderViewModel
            {
                TypeName = PermissionsEditViewModel.TypeDisplayName(resource.ResourceTypeId),
                Name = resource.Name,
                Icon = IconFor(resource.ResourceTypeId),
                Controller = controller,
                Id = resource.Id.ToString(),
                ListName = ListNameFor(resource.ResourceTypeId),
                Organization = resource.Parent,
                CanEditPermissions = canEditPermissions,
                CanEdit = canEdit,
                CanDelete = canDelete,
                RemovedByCatalogSync = resource.ResourceTypeId == nameof(AnnotationServer),
            };
        }

        /// <summary>The header of a user's page. Users hold permissions but are not a resource: no Permissions, no Organization.</summary>
        public static ObjectHeaderViewModel For(ApplicationUser user, bool canEdit, bool canDelete) => new ObjectHeaderViewModel
        {
            TypeName = "User",
            Name = $"{user.GivenName} {user.FamilyName}",
            Subtitle = user.UserName,
            Icon = "bi bi-person entity-icon-user",
            Controller = "ApplicationUsers",
            Id = user.Id,
            ListName = "Users",
            CanEdit = canEdit,
            CanDelete = canDelete,
        };

        /// <summary>Bootstrap icon classes for a resource type, as in the header and the organization's Resources list.</summary>
        public static string IconFor(string resourceTypeId) => resourceTypeId switch
        {
            nameof(AnnotationContext) => "bi bi-hdd entity-icon-volume",
            nameof(AnnotationServer) => "bi bi-database",
            nameof(OrganizationalUnit) => "bi bi-building text-org",
            nameof(Group) => "bi bi-people-fill entity-icon-group",
            nameof(CorrectionService) => "bi bi-rulers",
            nameof(SegmentationService) => "bi bi-diagram-3",
            _ => "bi bi-folder"
        };

        private static string ListNameFor(string resourceTypeId) => resourceTypeId switch
        {
            nameof(AnnotationContext) => "Annotated Volumes",
            nameof(AnnotationServer) => "Annotation Servers",
            nameof(OrganizationalUnit) => "Organizations",
            nameof(Group) => "Groups",
            nameof(CorrectionService) => "Correction Services",
            nameof(SegmentationService) => "Segmentation Services",
            _ => "Resources"
        };
    }
}
