using Viking.Identity.Server.WebManagement.Models;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Viking.Identity.Server.WebManagement.Models.ManageViewModels
{
    public class EnableAuthenticatorViewModel
    {
            [Required]
            [StringLength(FieldLimits.AuthenticatorCodeMaxLength, ErrorMessage = FieldLimits.LengthMessage, MinimumLength = FieldLimits.AuthenticatorCodeMinLength)]
            [DataType(DataType.Text)]
            [Display(Name = "Verification Code")]
            public string Code { get; set; }

            [BindNever]
            public string SharedKey { get; set; }

            [BindNever]
            public string AuthenticatorUri { get; set; }
    }
}
