using System;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Viking.Identity.Models;

namespace Viking.Identity.Server.WebManagement.Models.UserViewModels
{
    public class CreateResourceViewModel
    {
        [Display(Name = "Name")]
        [Required]
        [Remote(action: "VerifyUniqueName", controller: "Resources", AdditionalFields = nameof(ResourceTypeId))]
        public string Name { get; set; }

        [Display(Name = "Description")]
        public string Description { get; set; }

        [Display(Name = "Resource Type")]
        public virtual string ResourceTypeId { get; set; }

        [Display(Name = "Organizational Unit")]
        public long? ParentId { get; set; }
        public CreateResourceViewModel()
        { }

        public CreateResourceViewModel(CreateResourceViewModel template)
        {
            this.Name = template.Name;
            this.Description = template.Description;
            this.ResourceTypeId = template.ResourceTypeId;
            this.ParentId = template.ParentId;
        }
    }

    public class CreateOrgUnitViewModel : CreateResourceViewModel
    {
        public override string ResourceTypeId => nameof(OrganizationalUnit);
        public CreateOrgUnitViewModel() : base() { }
        public CreateOrgUnitViewModel(CreateResourceViewModel template) : base(template) { }
    }

    public class CreateGroupViewModel : CreateResourceViewModel
    {
        public override string ResourceTypeId => nameof(Group);

        [Display(Name = "Members")]
        public GroupMembershipViewModel Members { get; set; }

        public CreateGroupViewModel() : base() { }

        public CreateGroupViewModel(CreateResourceViewModel template) : base(template) { }
    }

    public class CreateAnnotationContextViewModel : CreateResourceViewModel
    {
        public override string ResourceTypeId => nameof(AnnotationContext);

        [Display(Name = "URL of volume")]
        public virtual Uri URL { get; set; }

        /// <summary>
        /// The annotation server chosen on the form, kept when the catalog syncs; null uses the one the VikingXML's
        /// VolumeToEndpoint names.
        /// </summary>
        [Display(Name = "Annotation Server")]
        public long? AnnotationServerId { get; set; }

        public CreateAnnotationContextViewModel() : base() { }
        public CreateAnnotationContextViewModel(CreateResourceViewModel template) : base(template) { }
    }

    public class CreateCorrectionServiceViewModel : CreateResourceViewModel
    {
        public override string ResourceTypeId => nameof(CorrectionService);

        [Display(Name = "Endpoint URL")]
        public virtual Uri Endpoint { get; set; }

        public CreateCorrectionServiceViewModel() : base() { }
        public CreateCorrectionServiceViewModel(CreateResourceViewModel template) : base(template)
        {
        }
    }

    public class CreateSegmentationServiceViewModel : CreateResourceViewModel
    {
        public override string ResourceTypeId => nameof(SegmentationService);

        [Display(Name = "Endpoint URL")]
        public virtual Uri Endpoint { get; set; }

        public CreateSegmentationServiceViewModel() : base() { }
        public CreateSegmentationServiceViewModel(CreateResourceViewModel template) : base(template)
        {
        }
    }
}
