using Viking.Identity.Server.WebManagement.Models;
using System.ComponentModel.DataAnnotations;

namespace Viking.Identity.Server.WebManagement.Models.UserViewModels
{
    public class AdminSetPasswordViewModel
    {
        public string UserId { get; set; }

        [Display(Name = "User")]
        public string UserName { get; set; }

        [Required]
        [StringLength(FieldLimits.PasswordMaxLength, ErrorMessage = FieldLimits.LengthMessage, MinimumLength = FieldLimits.PasswordMinLength)]
        [DataType(DataType.Password)]
        [Display(Name = "New password")]
        public string NewPassword { get; set; }

        [DataType(DataType.Password)]
        [Display(Name = "Confirm new password")]
        [Compare("NewPassword", ErrorMessage = "The new password and confirmation password do not match.")]
        public string ConfirmPassword { get; set; }
    }
}
