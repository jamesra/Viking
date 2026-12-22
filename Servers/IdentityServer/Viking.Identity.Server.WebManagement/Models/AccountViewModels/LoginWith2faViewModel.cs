using Viking.Identity.Server.WebManagement.Models;
using System.ComponentModel.DataAnnotations;

namespace Viking.Identity.Server.WebManagement.Models.AccountViewModels
{
    public class LoginWith2faViewModel
    {
        [Required]
        [StringLength(FieldLimits.AuthenticatorCodeMaxLength, ErrorMessage = FieldLimits.LengthMessage, MinimumLength = FieldLimits.AuthenticatorCodeMinLength)]
        [DataType(DataType.Text)]
        [Display(Name = "Authenticator code")]
        public string TwoFactorCode { get; set; }

        [Display(Name = "Remember this machine")]
        public bool RememberMachine { get; set; }

        public bool RememberMe { get; set; }
    }
}
