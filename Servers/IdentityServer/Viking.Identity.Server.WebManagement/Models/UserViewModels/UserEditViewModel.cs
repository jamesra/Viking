using System.ComponentModel.DataAnnotations;
using Viking.Identity.Models;

namespace Viking.Identity.Server.WebManagement.Models.UserViewModels
{
    /// <summary>
    /// The fields of a user that the user Edit page may change. Every other account field (user name, confirmation,
    /// lockout, two-factor, password) is left as it is in the database.
    /// </summary>
    public class UserEditViewModel
    {
        public string Id { get; set; }

        [Required(AllowEmptyStrings = false)]
        [Display(Name = "Given name")]
        public string GivenName { get; set; }

        [Required(AllowEmptyStrings = false)]
        [Display(Name = "Family name")]
        public string FamilyName { get; set; }

        [EmailAddress]
        [Display(Name = "Email")]
        public string Email { get; set; }

        [Phone]
        [Display(Name = "Phone number")]
        public string PhoneNumber { get; set; }

        public static UserEditViewModel For(ApplicationUser user) => new UserEditViewModel
        {
            Id = user.Id,
            GivenName = user.GivenName,
            FamilyName = user.FamilyName,
            Email = user.Email,
            PhoneNumber = user.PhoneNumber
        };
    }
}
