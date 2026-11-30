using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using WebApplication1.Models;

namespace WebApplication1.Controllers;

[Authorize]
[EnableRateLimiting("auth")]
[Route("Account")]
public sealed class AccountController(
    UserManager<AntlerUser> userManager,
    SignInManager<AntlerUser> signInManager,
    IConfiguration configuration,
    ILogger<AccountController> logger) : Controller
{
    [AllowAnonymous]
    [HttpGet("Login")]
    public IActionResult Login(string? returnUrl = null, string? error = null)
    {
        ViewData["GoogleEnabled"] = GoogleEnabled;
        ViewData["ReturnUrl"] = SafeReturnUrl(returnUrl);
        ViewData["ExternalError"] = error switch
        {
            "external" => "Google sign-in was cancelled or could not be completed. You can try again or sign in with email.",
            "account" => "That Google email already has an account. Sign in with that account first; automatic account linking is disabled.",
            "two-factor" => "This account requires additional verification. Sign in with another available method.",
            _ => null
        };
        return View(new LoginInputModel());
    }

    [AllowAnonymous]
    [HttpPost("Login")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginInputModel input, string? returnUrl = null)
    {
        if (!ModelState.IsValid)
        {
            ViewData["GoogleEnabled"] = GoogleEnabled;
            ViewData["ReturnUrl"] = SafeReturnUrl(returnUrl);
            return View(input);
        }

        var result = await signInManager.PasswordSignInAsync(
            input.Email.Trim(), input.Password, input.RememberMe, lockoutOnFailure: true);

        if (result.Succeeded)
            return LocalRedirect(SafeReturnUrl(returnUrl));

        if (result.IsLockedOut)
        {
            ModelState.AddModelError(string.Empty, "Too many unsuccessful attempts. Try again in 15 minutes.");
        }
        else
        {
            ModelState.AddModelError(string.Empty, "Email or password is incorrect.");
        }

        ViewData["GoogleEnabled"] = GoogleEnabled;
        ViewData["ReturnUrl"] = SafeReturnUrl(returnUrl);
        return View(input);
    }

    [AllowAnonymous]
    [HttpGet("Register")]
    public IActionResult Register(string? returnUrl = null)
    {
        ViewData["GoogleEnabled"] = GoogleEnabled;
        ViewData["ReturnUrl"] = SafeReturnUrl(returnUrl);
        return View(new RegisterInputModel());
    }

    [AllowAnonymous]
    [HttpPost("Register")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterInputModel input, string? returnUrl = null)
    {
        if (!ModelState.IsValid)
        {
            ViewData["GoogleEnabled"] = GoogleEnabled;
            ViewData["ReturnUrl"] = SafeReturnUrl(returnUrl);
            return View(input);
        }

        var user = new AntlerUser
        {
            UserName = input.Email.Trim(),
            Email = input.Email.Trim(),
            DisplayName = input.DisplayName.Trim()
        };
        var result = await userManager.CreateAsync(user, input.Password);
        if (!result.Succeeded)
        {
            AddIdentityErrors(result);
            ViewData["GoogleEnabled"] = GoogleEnabled;
            ViewData["ReturnUrl"] = SafeReturnUrl(returnUrl);
            return View(input);
        }

        await signInManager.SignInAsync(user, isPersistent: false);
        logger.LogInformation("A new Antler account was registered");
        return LocalRedirect(SafeReturnUrl(returnUrl));
    }

    [AllowAnonymous]
    [HttpPost("ExternalLogin")]
    [ValidateAntiForgeryToken]
    public IActionResult ExternalLogin(string provider, string? returnUrl = null)
    {
        if (!GoogleEnabled || !string.Equals(provider, "Google", StringComparison.Ordinal))
            return RedirectToAction(nameof(Login), new { error = "external" });

        var callbackUrl = Url.Action(
            nameof(ExternalLoginCallback),
            "Account",
            new { returnUrl = SafeReturnUrl(returnUrl) },
            Request.Scheme)!;
        var properties = signInManager.ConfigureExternalAuthenticationProperties(provider, callbackUrl);
        return Challenge(properties, provider);
    }

    [AllowAnonymous]
    [HttpGet("ExternalLoginCallback")]
    public async Task<IActionResult> ExternalLoginCallback(string? returnUrl = null)
    {
        var info = await signInManager.GetExternalLoginInfoAsync();
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
        if (info is null)
            return RedirectToAction(nameof(Login), new { error = "external" });

        if (!string.Equals(info.LoginProvider, "Google", StringComparison.Ordinal))
            return RedirectToAction(nameof(Login), new { error = "external" });

        var result = await signInManager.ExternalLoginSignInAsync(
            info.LoginProvider, info.ProviderKey, isPersistent: false);
        if (result.Succeeded)
            return LocalRedirect(SafeReturnUrl(returnUrl));
        if (result.IsLockedOut)
            return RedirectToAction(nameof(Login), new { error = "external" });
        if (result.RequiresTwoFactor)
            return RedirectToAction(nameof(Login), new { error = "two-factor" });

        var email = info.Principal.FindFirstValue(ClaimTypes.Email)?.Trim();
        var emailVerified = string.Equals(
            info.Principal.FindFirst("email_verified")?.Value, "true", StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(email) || !emailVerified)
            return RedirectToAction(nameof(Login), new { error = "external" });

        if (await userManager.FindByEmailAsync(email) is not null)
            return RedirectToAction(nameof(Login), new { error = "account" });

        var displayName = info.Principal.FindFirstValue(ClaimTypes.Name);
        if (string.IsNullOrWhiteSpace(displayName))
            displayName = email.Split('@', 2)[0];
        displayName = displayName.Trim();
        if (displayName.Length > 80) displayName = displayName[..80];

        var user = new AntlerUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            DisplayName = displayName
        };
        var createResult = await userManager.CreateAsync(user);
        if (!createResult.Succeeded)
        {
            logger.LogWarning("A Google sign-in account could not be created");
            if (await userManager.FindByEmailAsync(email) is not null)
                return RedirectToAction(nameof(Login), new { error = "account" });
            return RedirectToAction(nameof(Login), new { error = "external" });
        }

        var linkResult = await userManager.AddLoginAsync(user, info);
        if (!linkResult.Succeeded)
        {
            var deleteResult = await userManager.DeleteAsync(user);
            if (!deleteResult.Succeeded)
                logger.LogError("An unlinked Antler account could not be removed after Google sign-in failed");
            logger.LogWarning("A Google sign-in could not be associated with its Antler account");
            return RedirectToAction(nameof(Login), new { error = "external" });
        }

        await signInManager.SignInAsync(user, isPersistent: false);
        logger.LogInformation("A new Antler account was registered with Google");
        return LocalRedirect(SafeReturnUrl(returnUrl));
    }

    [AllowAnonymous]
    [HttpGet("ExternalLoginFailure")]
    public IActionResult ExternalLoginFailure() =>
        RedirectToAction(nameof(Login), new { error = "external" });

    [HttpGet("Manage")]
    public async Task<IActionResult> Manage(string? status = null)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        return View(await BuildManagementModel(user, status));
    }

    [HttpPost("Manage/Profile")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateProfile([Bind(Prefix = "Profile")] ProfileInputModel input)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        if (!ModelState.IsValid)
            return View("Manage", await BuildManagementModel(user, null, input, new PasswordChangeInputModel()));

        user.DisplayName = input.DisplayName.Trim();
        var result = await userManager.UpdateAsync(user);
        if (!result.Succeeded)
        {
            AddIdentityErrors(result);
            return View("Manage", await BuildManagementModel(user, null, input, new PasswordChangeInputModel()));
        }

        await signInManager.RefreshSignInAsync(user);
        return RedirectToAction(nameof(Manage), new { status = "profile-updated" });
    }

    [HttpPost("Manage/Password")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword([Bind(Prefix = "Password")] PasswordChangeInputModel input)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        if (!ModelState.IsValid)
            return View("Manage", await BuildManagementModel(user, null, new ProfileInputModel { DisplayName = user.DisplayName }, input));

        var result = await userManager.HasPasswordAsync(user)
            ? await userManager.ChangePasswordAsync(user, input.CurrentPassword, input.NewPassword)
            : await userManager.AddPasswordAsync(user, input.NewPassword);
        if (!result.Succeeded)
        {
            AddIdentityErrors(result);
            return View("Manage", await BuildManagementModel(user, null, new ProfileInputModel { DisplayName = user.DisplayName }, input));
        }

        await signInManager.RefreshSignInAsync(user);
        return RedirectToAction(nameof(Manage), new { status = "password-updated" });
    }

    [HttpPost("Logout")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await signInManager.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    private bool GoogleEnabled =>
        !string.IsNullOrWhiteSpace(configuration["Authentication:Google:ClientId"])
        && !string.IsNullOrWhiteSpace(configuration["Authentication:Google:ClientSecret"]);

    private string SafeReturnUrl(string? returnUrl) =>
        Url.IsLocalUrl(returnUrl) ? returnUrl! : Url.Content("~/");

    private async Task<AccountManagementViewModel> BuildManagementModel(
        AntlerUser user,
        string? status,
        ProfileInputModel? profile = null,
        PasswordChangeInputModel? password = null)
    {
        var message = status switch
        {
            "profile-updated" => "Your profile was updated.",
            "password-updated" => "Your password was updated.",
            _ => null
        };
        var hasPassword = await userManager.HasPasswordAsync(user);
        var logins = await userManager.GetLoginsAsync(user);
        return new AccountManagementViewModel
        {
            Email = user.Email ?? "",
            Profile = profile ?? new ProfileInputModel { DisplayName = user.DisplayName },
            Password = password ?? new PasswordChangeInputModel(),
            HasPassword = hasPassword,
            ExternalProviders = logins.Select(login => login.ProviderDisplayName ?? login.LoginProvider).ToArray(),
            StatusMessage = message
        };
    }

    private void AddIdentityErrors(IdentityResult result)
    {
        foreach (var error in result.Errors)
            ModelState.AddModelError(string.Empty, error.Description);
    }
}
