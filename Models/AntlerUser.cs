using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;

namespace WebApplication1.Models;

public sealed class AntlerUser : IdentityUser
{
    [Required, StringLength(80, MinimumLength = 1)]
    public string DisplayName { get; set; } = "";
}
