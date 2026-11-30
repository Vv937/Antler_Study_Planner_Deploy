using Microsoft.EntityFrameworkCore;
using WebApplication1.Security;

namespace WebApplication1.Data;

public sealed class AuthDbContext(
    DbContextOptions<AuthDbContext> options,
    CurrentUserContext currentUser) : AntlerDbContext(options, currentUser);
