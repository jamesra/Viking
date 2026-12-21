using System.ComponentModel.DataAnnotations;
using Viking.Identity.Models;

namespace Viking.Identity.Server.WebManagement.Models.UserViewModels
{
    /// <summary>
    /// The Permissions page of one resource of any type. An annotated volume (annotation context) also shows, on the
    /// same page, Read / Annotate / Review on the annotation server it uses, when it has one.
    /// </summary>
    public class PermissionsEditViewModel
    {
        public long ResourceId { get; set; }

        public string ResourceName { get; set; }

        public string ResourceTypeId { get; set; }

        /// <summary>Glossary name of the resource's type, shown under the page title.</summary>
        public string TypeName => TypeDisplayName(ResourceTypeId);

        /// <summary>The resource's organization, or null.</summary>
        public long? ParentId { get; set; }

        /// <summary>Where Save and Cancel return: see <see cref="ReturnTo"/>.</summary>
        public (string Controller, string Action, long? Id) Return => ReturnTo(ResourceTypeId, ResourceId, ParentId);

        /// <summary>
        /// The resource's Details page. A generic resource has no page of its own, so it returns to its
        /// organization's page, or to the Dashboard when it has none.
        /// </summary>
        public static (string Controller, string Action, long? Id) ReturnTo(string resourceTypeId, long resourceId, long? parentId)
        {
            var controller = DetailsControllerFor(resourceTypeId);
            if (controller != null)
                return (controller, "Details", resourceId);
            if (parentId.HasValue)
                return ("OrganizationalUnits", "Details", parentId);
            return ("Home", "Index", null);
        }

        public bool IsAnnotatedVolume => ResourceTypeId == nameof(AnnotationContext);

        /// <summary>The resource's own grants.</summary>
        public ResourcePermissionsEditGridViewModel Permissions { get; set; }

        /// <summary>
        /// Id of an annotated volume's annotation server, or null when it has none (images only) or the resource is
        /// another type. Display only: the POST takes the server from the annotated volume, never from this value.
        /// </summary>
        public long? DatabaseId { get; set; }

        public string DatabaseName { get; set; }

        /// <summary>Rights to the annotation server. Null when there is none, or the user cannot edit it.</summary>
        public ResourcePermissionsEditGridViewModel Database { get; set; }

        /// <summary>True when the annotated volume has a server whose grants this user may not edit.</summary>
        [Display(Name = "Annotation server permissions hidden")]
        public bool DatabaseNotEditable { get; set; }

        public static string TypeDisplayName(string resourceTypeId) => resourceTypeId switch
        {
            nameof(AnnotationContext) => "Annotated Volume",
            nameof(AnnotationServer) => "Annotation server",
            nameof(OrganizationalUnit) => "Organization",
            nameof(Group) => "Group",
            nameof(CorrectionService) => "Correction service",
            nameof(SegmentationService) => "Segmentation service",
            _ => "Resource"
        };

        /// <summary>Controller of the type's Details page, or null for a generic resource, which has none.</summary>
        public static string DetailsControllerFor(string resourceTypeId) => resourceTypeId switch
        {
            nameof(AnnotationContext) => "AnnotationContexts",
            nameof(AnnotationServer) => "AnnotationServers",
            nameof(OrganizationalUnit) => "OrganizationalUnits",
            nameof(Group) => "Groups",
            nameof(CorrectionService) => "CorrectionServices",
            nameof(SegmentationService) => "SegmentationServices",
            _ => null
        };
    }
}
