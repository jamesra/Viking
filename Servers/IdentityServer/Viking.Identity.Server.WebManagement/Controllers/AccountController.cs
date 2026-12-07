using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viking.Identity.Data;
using Viking.Identity.Models;
using Viking.Identity.Server.WebManagement.Extensions;
using Viking.Identity.Server.WebManagement.Models.AccountViewModels;
using Viking.Identity.Server;
using Viking.Identity.Server.Services;
using Viking.Identity.Server.Extensions.Services;

namespace Viking.Identity.Server.WebManagement.Controllers
{
    [Authorize]
    [Route("[controller]/[action]")]
    public class AccountController : Controller
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly IEmailSender _emailSender;
        private readonly ILogger _logger;
        private readonly ApplicationDbContext _context;
        private readonly Microsoft.AspNetCore.Hosting.IWebHostEnvironment _env;
        private readonly VikingIdentityServerOptions _identityServerOptions;
        private readonly CollaboratorOnboardingService _collaboratorOnboarding;
        private readonly UserTokenRevocation _tokenRevocation;

        public AccountController(
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            IEmailSender emailSender,
            ApplicationDbContext context,
            ILogger<AccountController> logger,
            IWebHostEnvironment env,
            IOptions<VikingIdentityServerOptions> identityServerOptions,
            CollaboratorOnboardingService collaboratorOnboarding,
            UserTokenRevocation tokenRevocation)
        {
            _tokenRevocation = tokenRevocation;
            _env = env;
            _userManager = userManager;
            _signInManager = signInManager;
            _emailSender = emailSender;
            _context = context;
            _logger = logger;
            _identityServerOptions = identityServerOptions?.Value;
            _collaboratorOnboarding = collaboratorOnboarding;
        }

        [TempData]
        public string ErrorMessage { get; set; }

        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> Login(string returnUrl = null)
        {
            // Clear the existing external cookie to ensure a clean login process
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);

            ViewData["ReturnUrl"] = returnUrl;
            return View();
        }

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(LoginViewModel model, string returnUrl = null)
        {
            ViewData["ReturnUrl"] = returnUrl;
            if (ModelState.IsValid)
            {
                // This doesn't count login failures towards account lockout
                // To enable password failures to trigger account lockout, set lockoutOnFailure: true
                var result = await _signInManager.PasswordSignInAsync(model.Username, model.Password, model.RememberMe, lockoutOnFailure: true);
                if (result.Succeeded)
                {
                    _logger.LogInformation("User logged in.");
                    return RedirectToLocal(returnUrl);
                }
                if (result.RequiresTwoFactor)
                {
                    return RedirectToAction(nameof(LoginWith2fa), new { returnUrl, model.RememberMe });
                }
                if (result.IsLockedOut)
                {
                    _logger.LogWarning("User account locked out.");
                    return RedirectToAction(nameof(Lockout));
                }
                else
                {
                    ModelState.AddModelError(string.Empty, "Invalid login attempt.");
                    return View(model);
                }
            }

            // If we got this far, something failed, redisplay form
            return View(model);
        }

        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> LoginWith2fa(bool rememberMe, string returnUrl = null)
        {
            // Ensure the user has gone through the username & password screen first
            var user = await _signInManager.GetTwoFactorAuthenticationUserAsync();

            if (user == null)
            {
                throw new ApplicationException($"Unable to load two-factor authentication user.");
            }

            var model = new LoginWith2faViewModel { RememberMe = rememberMe };
            ViewData["ReturnUrl"] = returnUrl;

            return View(model);
        }

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> LoginWith2fa(LoginWith2faViewModel model, bool rememberMe, string returnUrl = null)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = await _signInManager.GetTwoFactorAuthenticationUserAsync();
            if (user == null)
            {
                throw new ApplicationException($"Unable to load user with ID '{_userManager.GetUserId(User)}'.");
            }

            var authenticatorCode = model.TwoFactorCode.Replace(" ", string.Empty).Replace("-", string.Empty);

            var result = await _signInManager.TwoFactorAuthenticatorSignInAsync(authenticatorCode, rememberMe, model.RememberMachine);

            if (result.Succeeded)
            {
                _logger.LogInformation("User with ID {UserId} logged in with 2fa.", user.Id);
                return RedirectToLocal(returnUrl);
            }
            else if (result.IsLockedOut)
            {
                _logger.LogWarning("User with ID {UserId} account locked out.", user.Id);
                return RedirectToAction(nameof(Lockout));
            }
            else
            {
                _logger.LogWarning("Invalid authenticator code entered for user with ID {UserId}.", user.Id);
                ModelState.AddModelError(string.Empty, "Invalid authenticator code.");
                return View();
            }
        }

        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> LoginWithRecoveryCode(string returnUrl = null)
        {
            // Ensure the user has gone through the username & password screen first
            var user = await _signInManager.GetTwoFactorAuthenticationUserAsync();
            if (user == null)
            {
                throw new ApplicationException($"Unable to load two-factor authentication user.");
            }

            ViewData["ReturnUrl"] = returnUrl;

            return View();
        }

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> LoginWithRecoveryCode(LoginWithRecoveryCodeViewModel model, string returnUrl = null)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = await _signInManager.GetTwoFactorAuthenticationUserAsync();
            if (user == null)
            {
                throw new ApplicationException($"Unable to load two-factor authentication user.");
            }

            var recoveryCode = model.RecoveryCode.Replace(" ", string.Empty);

            var result = await _signInManager.TwoFactorRecoveryCodeSignInAsync(recoveryCode);

            if (result.Succeeded)
            {
                _logger.LogInformation("User with ID {UserId} logged in with a recovery code.", user.Id);
                return RedirectToLocal(returnUrl);
            }
            if (result.IsLockedOut)
            {
                _logger.LogWarning("User with ID {UserId} account locked out.", user.Id);
                return RedirectToAction(nameof(Lockout));
            }
            else
            {
                _logger.LogWarning("Invalid recovery code entered for user with ID {UserId}", user.Id);
                ModelState.AddModelError(string.Empty, "Invalid recovery code entered.");
                return View();
            }
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult Lockout()
        {
            return View();
        }

        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> Register(string returnUrl = null, string invite = null)
        {
            ViewData["ReturnUrl"] = returnUrl;
            var model = new RegisterViewModel();

            if (!string.IsNullOrWhiteSpace(invite))
            {
                var inviteInfo = await _collaboratorOnboarding.GetInviteInfoAsync(invite);
                ViewData["Invite"] = invite;
                if (inviteInfo.IsValid)
                {
                    model.Email = inviteInfo.Email;
                    model.EmailLocked = true;
                    ViewData["InviteMessage"] =
                        $"You are joining organization {inviteInfo.OrganizationalUnitName} for volume {inviteInfo.AnnotationContextName}.";
                }
                else
                {
                    ModelState.AddModelError(string.Empty, inviteInfo.ErrorMessage ?? "Invalid invite.");
                }
            }

            return View(model);
        }

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Register(RegisterViewModel model, string returnUrl = null, string invite = null)
        {
            ViewData["ReturnUrl"] = returnUrl;
            ViewData["Invite"] = invite;

            if (!string.IsNullOrWhiteSpace(invite))
            {
                var inviteInfo = await _collaboratorOnboarding.GetInviteInfoAsync(invite);
                if (!inviteInfo.IsValid)
                {
                    ModelState.AddModelError(string.Empty, inviteInfo.ErrorMessage ?? "Invalid invite.");
                }
                else
                {
                    model.Email = inviteInfo.Email;
                    model.EmailLocked = true;
                    ViewData["InviteMessage"] =
                        $"You are joining organization {inviteInfo.OrganizationalUnitName} for volume {inviteInfo.AnnotationContextName}.";
                }
            }

            if (ModelState.IsValid)
            {
                bool firstUser = _userManager.Users.Any() == false;
                bool registeredViaInvite = !string.IsNullOrWhiteSpace(invite);
                var user = new ApplicationUser
                {
                    UserName = model.Username,
                    Email = model.Email,
                    GivenName = model.GivenName,
                    FamilyName = model.FamilyName,
                    // Invite was delivered to this address; treat it as verified.
                    EmailConfirmed = registeredViaInvite
                };
                var result = await _userManager.CreateAsync(user, model.Password);
                if (result.Succeeded)
                {
                    _logger.LogInformation("User created a new account with password.");

                    if (firstUser)
                    {
                        await _userManager.AddToRoleAsync(user, Special.Roles.Admin);
                        _logger.LogInformation("First user registered - automatically assigned admin role.");
                    }

                    // Add all users to the "Everyone" group
                    var everyoneGroupAssignment = new UserToGroupAssignment
                    {
                        UserId = user.Id,
                        GroupId = Special.Groups.Everyone
                    };
                    _context.UserToGroupAssignments.Add(everyoneGroupAssignment);
                    await _context.SaveChangesAsync();

                    if (registeredViaInvite)
                    {
                        try
                        {
                            await _collaboratorOnboarding.RedeemInviteAsync(invite, user.Id, user.Email);
                            _logger.LogInformation("Redeemed collaborator invite for user {UserId}", user.Id);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Failed to redeem collaborator invite for user {UserId}", user.Id);
                            ModelState.AddModelError(string.Empty,
                                "Your account was created, but the invite could not be applied: " + ex.Message +
                                " Contact an administrator to finish granting access.");
                            // Do not treat as a successful invite registration redirect.
                            try
                            {
                                if (_env == null || !_env.IsDevelopment())
                                {
                                    var code = await _userManager.GenerateEmailConfirmationTokenAsync(user);
                                    var callbackUrl = Url.EmailConfirmationLink(user.Id, code, Request.Scheme, ManagementLinkBaseUrl);
                                    await _emailSender.SendEmailConfirmationAsync(model.Email, callbackUrl);
                                }
                            }
                            catch (System.Net.Mail.SmtpException e)
                            {
                                _logger.LogError("SMTP Error sending confirmation E-mail.\n" + e.ToString());
                            }

                            await _signInManager.SignInAsync(user, isPersistent: false);
                            return View(model);
                        }

                        await _signInManager.SignInAsync(user, isPersistent: false);
                        _logger.LogInformation("User created a new account via collaborator invite.");
                        return RedirectToLocal(returnUrl);
                    }

                    try
                    {
                        if (_env == null || !_env.IsDevelopment())
                        {
                            var code = await _userManager.GenerateEmailConfirmationTokenAsync(user);
                            var callbackUrl = Url.EmailConfirmationLink(user.Id, code, Request.Scheme, ManagementLinkBaseUrl);
                            await _emailSender.SendEmailConfirmationAsync(model.Email, callbackUrl);
                        }
                    }
                    catch (System.Net.Mail.SmtpException e)
                    {
                        _logger.LogError("SMTP Error sending confirmation E-mail.\n" + e.ToString());
                        AddErrors(IdentityResult.Failed( new IdentityError() { Description = "SMTP server could not send confirmation E-mail", Code = "500" } ));
                    }

                    if (_env != null && _env.IsDevelopment() && !user.EmailConfirmed)
                    {
                        user.EmailConfirmed = true;
                        await _userManager.UpdateAsync(user);
                    }

                    if (user.EmailConfirmed)
                    {
                        await _signInManager.SignInAsync(user, isPersistent: false);
                    }

                    _logger.LogInformation("User created a new account with password.");
                    return RedirectToLocal(returnUrl);
                }
                AddErrors(result);
            }

            // If we got this far, something failed, redisplay form
            
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            await _signInManager.SignOutAsync();
            _logger.LogInformation("User logged out.");
            return RedirectToAction(nameof(HomeController.Index), "Home");
        }

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public IActionResult ExternalLogin(string provider, string returnUrl = null)
        {
            // Request a redirect to the external login provider.
            var redirectUrl = Url.Action(nameof(ExternalLoginCallback), "Account", new { returnUrl });
            var properties = _signInManager.ConfigureExternalAuthenticationProperties(provider, redirectUrl);
            return Challenge(properties, provider);
        }

        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> ExternalLoginCallback(string returnUrl = null, string remoteError = null)
        {
            if (remoteError != null)
            {
                ErrorMessage = $"Error from external provider: {remoteError}";
                return RedirectToAction(nameof(Login));
            }
            var info = await _signInManager.GetExternalLoginInfoAsync();
            if (info == null)
            {
                return RedirectToAction(nameof(Login));
            }

            // Sign in the user with this external login provider if the user already has a login.
            var result = await _signInManager.ExternalLoginSignInAsync(info.LoginProvider, info.ProviderKey, isPersistent: false, bypassTwoFactor: false);
            if (result.Succeeded)
            {
                _logger.LogInformation("User logged in with {Name} provider.", info.LoginProvider);
                return RedirectToLocal(returnUrl);
            }
            if (result.RequiresTwoFactor)
            {
                return RedirectToAction(nameof(LoginWith2fa), new { returnUrl, rememberMe = false });
            }
            if (result.IsLockedOut)
            {
                return RedirectToAction(nameof(Lockout));
            }
            else
            {
                // If the user does not have an account, then ask the user to create an account.
                ViewData["ReturnUrl"] = returnUrl;
                ViewData["LoginProvider"] = info.LoginProvider;
                var email = info.Principal.FindFirstValue(ClaimTypes.Email);
                return View("ExternalLogin", new ExternalLoginViewModel { Email = email });
            }
        }

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ExternalLoginConfirmation(ExternalLoginViewModel model, string returnUrl = null)
        {
            if (ModelState.IsValid)
            {
                // Get the information about the user from the external login provider
                var info = await _signInManager.GetExternalLoginInfoAsync();
                if (info == null)
                {
                    throw new ApplicationException("Error loading external login information during confirmation.");
                }
                bool firstUser = _userManager.Users.Any() == false;
                var user = new ApplicationUser { UserName = model.Email, Email = model.Email, EmailConfirmed = true };
                var result = await _userManager.CreateAsync(user);
                if (result.Succeeded)
                {
                    if (firstUser)
                    {
                        await _userManager.AddToRoleAsync(user, Special.Roles.Admin);
                        _logger.LogInformation("First user registered via external login - automatically assigned admin role.");
                    }

                    var everyoneGroupAssignment = new UserToGroupAssignment
                    {
                        UserId = user.Id,
                        GroupId = Special.Groups.Everyone
                    };
                    _context.UserToGroupAssignments.Add(everyoneGroupAssignment);
                    await _context.SaveChangesAsync();

                    result = await _userManager.AddLoginAsync(user, info);
                    if (result.Succeeded)
                    {
                        await _signInManager.SignInAsync(user, isPersistent: false);
                        _logger.LogInformation("User created an account using {Name} provider.", info.LoginProvider);
                        return RedirectToLocal(returnUrl);
                    }
                }
                AddErrors(result);
            }

            ViewData["ReturnUrl"] = returnUrl;
            return View(nameof(ExternalLogin), model);
        }

        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> ConfirmEmail(string userId, string code)
        {
            if (userId == null || code == null)
            {
                _logger.LogInformation("Confirm E-mail response for missing user {name}.", userId);
                return RedirectToAction(nameof(HomeController.Index), "Home");
            }
            var user = await _userManager.FindByIdAsync(userId);
            if (user == null)
            {
                throw new ApplicationException($"Unable to load user with ID '{userId}'.");
            }
            var result = await _userManager.ConfirmEmailAsync(user, code);

            //If the E-mail is confirmed notify the administrators that a new user exists and they need to assign organizations and rights
            if(result.Succeeded)
            {
                //Ask the user what organization and roles they'd like
                return RedirectToAction(nameof(ManageController.RequestClaims), "Manage");
            }

            return View(result.Succeeded ? "ConfirmEmail" : "Error");
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult ForgotPassword()
        {
            return View();
        }

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
        {
            if (ModelState.IsValid)
            {
                var user = await _userManager.FindByEmailAsync(model.Email);
                if (user == null || !(await _userManager.IsEmailConfirmedAsync(user)))
                {
                    // Don't reveal that the user does not exist or is not confirmed
                    return RedirectToAction(nameof(ForgotPasswordConfirmation));
                }

                // For more information on how to enable account confirmation and password reset please
                // visit https://go.microsoft.com/fwlink/?LinkID=532713
                var code = await _userManager.GeneratePasswordResetTokenAsync(user);
                var callbackUrl = Url.ResetPasswordCallbackLink(user.Id, code, Request.Scheme, ManagementLinkBaseUrl);
                await _emailSender.SendEmailAsync(new string[] { model.Email }, "Reset Password",
                   $"Please reset your password by clicking here: <a href='{callbackUrl}'>link</a>");
                return RedirectToAction(nameof(ForgotPasswordConfirmation));
            }

            // If we got this far, something failed, redisplay form
            return View(model);
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult ForgotPasswordConfirmation()
        {
            return View();
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult ResetPassword(string code = null)
        {
            if (code == null)
            {
                throw new ApplicationException("A code must be supplied for password reset.");
            }
            var model = new ResetPasswordViewModel { Code = code };
            return View(model);
        }

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }
            var user = await _userManager.FindByEmailAsync(model.Email);
            if (user == null)
            {
                // Don't reveal that the user does not exist
                return RedirectToAction(nameof(ResetPasswordConfirmation));
            }
            var result = await _userManager.ResetPasswordAsync(user, model.Code, model.Password);
            if (result.Succeeded)
            {
                // A reset may follow a lost device: sign the user out of every app.
                await _tokenRevocation.RevokeAllAsync(user.Id, "an emailed password reset");
                return RedirectToAction(nameof(ResetPasswordConfirmation));
            }
            AddErrors(result);
            return View();
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult ResetPasswordConfirmation()
        {
            return View();
        }


        [HttpGet]
        public IActionResult AccessDenied()
        {
            return View();
        }

        #region Helpers

        private void AddErrors(IdentityResult result)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }
        }

        private IActionResult RedirectToLocal(string returnUrl)
        {
            if (Url.IsLocalUrl(returnUrl))
            {
                return Redirect(returnUrl);
            }

            if (IsSafeIssuerAuthorizeReturnUrl(returnUrl))
            {
                return Redirect(returnUrl);
            }

            _logger.LogWarning(
                "Rejected non-local login ReturnUrl (not issuer authorize). ReturnUrl={ReturnUrl}, Authority={Authority}",
                returnUrl,
                _identityServerOptions?.Authority);
            return RedirectToAction(nameof(HomeController.Index), "Home");
        }

        /// <summary>
        /// Allows Duende's absolute ReturnUrl back to the issuer authorize endpoint after login on :4001.
        /// Only the Authority host and /connect/authorize paths are accepted (open-redirect safe).
        /// Authority must be the OIDC issuer (:5001), not ManagementPublicUrl (:4001).
        /// </summary>
        private bool IsSafeIssuerAuthorizeReturnUrl(string returnUrl)
        {
            if (string.IsNullOrWhiteSpace(returnUrl) || string.IsNullOrWhiteSpace(_identityServerOptions?.Authority))
            {
                return false;
            }

            if (!Uri.TryCreate(returnUrl, UriKind.Absolute, out var returnUri))
            {
                return false;
            }

            if (!Uri.TryCreate(_identityServerOptions.Authority.TrimEnd('/') + "/", UriKind.Absolute, out var authorityUri))
            {
                return false;
            }

            if (!string.Equals(returnUri.Scheme, authorityUri.Scheme, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(returnUri.Authority, authorityUri.Authority, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var path = returnUri.AbsolutePath.TrimEnd('/');
            return path.Equals("/connect/authorize", StringComparison.OrdinalIgnoreCase)
                || path.Equals("/connect/authorize/callback", StringComparison.OrdinalIgnoreCase);
        }

        private string ManagementLinkBaseUrl => _identityServerOptions.GetManagementPublicBaseUrl();

        #endregion
    }
}
