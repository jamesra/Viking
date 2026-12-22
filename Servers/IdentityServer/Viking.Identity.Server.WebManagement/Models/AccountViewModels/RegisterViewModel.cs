using Viking.Identity.Server.WebManagement.Models;
using System.ComponentModel.DataAnnotations;

namespace Viking.Identity.Server.WebManagement.Models.AccountViewModels
{
    public class RegisterViewModel
    {
        [Required]
        [StringLength(FieldLimits.UsernameMaxLength, ErrorMessage = FieldLimits.LengthMessage, MinimumLength = FieldLimits.UsernameMinLength)]
        [Display(Name = "Username")]
        public string Username { get; set; }

        [Required]
        [EmailAddress]
        [Display(Name = "Email")]
        public string Email { get; set; }

        [Required]
        [StringLength(FieldLimits.PasswordMaxLength, ErrorMessage = FieldLimits.LengthMessage, MinimumLength = FieldLimits.PasswordMinLength)]
        [DataType(DataType.Password)]
        [Display(Name = "Password")]
        public string Password { get; set; }

        [DataType(DataType.Password)]
        [Display(Name = "Confirm password")]
        [Compare("Password", ErrorMessage = "The password and confirmation password do not match.")]
        public string ConfirmPassword { get; set; }

        [DataType(DataType.Text)]
        [Required(AllowEmptyStrings = false)]
        [Display(Name = "First Name", Description = "Given Name")]
        public string GivenName { get; set; }

        [DataType(DataType.Text)]
        [Required(AllowEmptyStrings = false)]
        [Display(Name = "Last Name", Description = "Family Name")]
        public string FamilyName { get; set; }

        /// <summary>
        /// When true, the email field is pre-filled from a collaborator invite and should not be edited.
        /// </summary>
        public bool EmailLocked { get; set; }
    }
}
