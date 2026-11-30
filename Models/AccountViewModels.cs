using System.ComponentModel.DataAnnotations;

namespace WebApplication1.Models;

public sealed class RegisterInputModel
{
    [Required, StringLength(80, MinimumLength = 1)]
    [Display(Name = "Your name")]
    public string DisplayName { get; set; } = "";

    [Required, EmailAddress, StringLength(256)]
    public string Email { get; set; } = "";

    [Required, DataType(DataType.Password), StringLength(100, MinimumLength = 12)]
    public string Password { get; set; } = "";

    [Required, DataType(DataType.Password), Compare(nameof(Password))]
    [Display(Name = "Confirm password")]
    public string ConfirmPassword { get; set; } = "";
}

public sealed class LoginInputModel
{
    [Required, EmailAddress, StringLength(256)]
    public string Email { get; set; } = "";

    [Required, DataType(DataType.Password)]
    public string Password { get; set; } = "";

    [Display(Name = "Keep me signed in")]
    public bool RememberMe { get; set; }
}

public sealed class ProfileInputModel
{
    [Required, StringLength(80, MinimumLength = 1)]
    [Display(Name = "Display name")]
    public string DisplayName { get; set; } = "";
}

public sealed class PasswordChangeInputModel
{
    [DataType(DataType.Password)]
    [Display(Name = "Current password")]
    public string CurrentPassword { get; set; } = "";

    [Required, DataType(DataType.Password), StringLength(100, MinimumLength = 12)]
    [Display(Name = "New password")]
    public string NewPassword { get; set; } = "";

    [Required, DataType(DataType.Password), Compare(nameof(NewPassword))]
    [Display(Name = "Confirm new password")]
    public string ConfirmPassword { get; set; } = "";
}

public sealed class AccountManagementViewModel
{
    public string Email { get; init; } = "";
    public ProfileInputModel Profile { get; init; } = new();
    public PasswordChangeInputModel Password { get; init; } = new();
    public bool HasPassword { get; init; }
    public IReadOnlyList<string> ExternalProviders { get; init; } = [];
    public string? StatusMessage { get; init; }
}
