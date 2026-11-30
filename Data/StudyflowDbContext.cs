using WebApplication1.Security;
using Microsoft.EntityFrameworkCore;

namespace WebApplication1.Data;

public sealed class StudyflowDbContext(
    DbContextOptions<StudyflowDbContext> options,
    CurrentUserContext currentUser) : AntlerDbContext(options, currentUser);
