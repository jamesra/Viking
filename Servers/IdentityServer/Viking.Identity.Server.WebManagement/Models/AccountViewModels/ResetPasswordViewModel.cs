using Viking.Identity.Server.WebManagement.Models;
using System.ComponentModel.DataAnnotations;

namespace Viking.Identity.Server.WebManagement.Models.AccountViewModels
{
    public class ResetPasswordViewModel
    {
        [Required]
        [EmailAddress]
        public string Email { get; set; }

        [Required]
        [StringLength(FieldLimits.PasswordMaxLength, ErrorMessage = FieldLimits.LengthMessage, MinimumLength = FieldLimits.PasswordMinLength)]
        [DataType(DataType.Password)]
        public string Password { get; set; }

        [DataType(DataType.Password)]
        [Display(Name = "Confirm password")]
        [Compare("Password", ErrorMessage = "The password and confirmation password do not match.")]
        public string ConfirmPassword { get; set; }

        public string Code { get; set; }
    }
}
