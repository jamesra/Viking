using System.Collections.Generic;
using System.Linq;
using Viking.Identity.Models;

namespace Viking.Identity.Server.WebManagement.Models.UserViewModels
{
    /// <summary>
    /// One type's group in the organization page's Resources list: the resources of that type whose Parent is the
    /// organization, ordered by <see cref="ListOrder"/>, and the controller of their Details and Create pages.
    /// </summary>
    public class OrganizationResourceGroup
    {
        /// <summary>Plural glossary name, used as the group heading.</summary>
        public string Heading { get; init; }

        /// <summary>Text of the Create link, or null when the type has no Create page here (annotation servers: the
        /// Volume Catalog Sync creates them).</summary>
        public string CreateLabel { get; init; }

        /// <summary>Controller of the items' Details page and of the Create page; null for generic resources, which
        /// have no page and are listed as plain text.</summary>
        public string Controller { get; init; }

        /// <summary>Bootstrap icon classes for the heading.</summary>
        public string Icon { get; init; }

        public List<Resource> Items { get; init; }

        /// <summary>
        /// The groups of <paramref name="org"/>'s resources (needs <see cref="OrganizationalUnit.Children"/> loaded),
        /// in the page's fixed order. Resources of the generic type, which the site does not create, form a last
        /// group only when there are any.
        /// </summary>
        public static List<OrganizationResourceGroup> For(OrganizationalUnit org)
        {
            var children = org.Children;
            var groups = new List<OrganizationResourceGroup>
            {
                Of<AnnotationContext>(children, "Annotated Volumes", "Create Annotated Volume"),
                Of<AnnotationServer>(children, "Annotation Servers", null),
                Of<Group>(children, "Groups", "Create Group"),
                Of<CorrectionService>(children, "Correction Services", "Create Correction Service"),
                Of<SegmentationService>(children, "Segmentation Services", "Create Segmentation Service"),
                new OrganizationResourceGroup
                {
                    Heading = "Child Organizations",
                    CreateLabel = "Create Child Organization",
                    Controller = PermissionsEditViewModel.DetailsControllerFor(nameof(OrganizationalUnit)),
                    Icon = ObjectHeaderViewModel.IconFor(nameof(OrganizationalUnit)),
                    Items = ListOrder.Tree(children.OfType<OrganizationalUnit>()).Select(t => (Resource)t.Org).ToList(),
                },
            };

            var other = children.Where(c => c.GetType() == typeof(Resource)).ByName().ToList();
            if (other.Count > 0)
            {
                groups.Add(new OrganizationResourceGroup
                {
                    Heading = "Other Resources",
                    Controller = PermissionsEditViewModel.DetailsControllerFor(nameof(Resource)),
                    Icon = ObjectHeaderViewModel.IconFor(nameof(Resource)),
                    Items = other,
                });
            }

            return groups;
        }

        private static OrganizationResourceGroup Of<T>(IEnumerable<Resource> children, string heading, string createLabel)
            where T : Resource => new OrganizationResourceGroup
            {
                Heading = heading,
                CreateLabel = createLabel,
                Controller = PermissionsEditViewModel.DetailsControllerFor(typeof(T).Name),
                Icon = ObjectHeaderViewModel.IconFor(typeof(T).Name),
                Items = children.OfType<T>().ByName().Cast<Resource>().ToList(),
            };
    }
}
