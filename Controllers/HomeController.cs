using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using WebApplication1.Data;
using WebApplication1.Models;
using WebApplication1.Security;

namespace WebApplication1.Controllers;

[Authorize]
public class HomeController : Controller
{
    private readonly ILogger<HomeController> _logger;
    private readonly StudyflowDbContext _db;

    public HomeController(ILogger<HomeController> logger, StudyflowDbContext db)
    {
        _logger = logger;
        _db = db;
    }

    public async Task<IActionResult> Index(int? editAssessment)
    {
        var userId = User.GetRequiredUserId();
        var assessments = await _db.Assessments.AsNoTracking()
            .Where(item => item.OwnerId == userId)
            .OrderBy(item => item.Deadline)
            .ToListAsync();
        return View(new DashboardViewModel
        {
            Assessments = assessments,
            FlashMessage = TempData["AssessmentMessage"] as string,
            EditAssessmentId = assessments.Any(item => item.Id == editAssessment) ? editAssessment : null
        });
    }

    [AllowAnonymous]
    public IActionResult Privacy()
    {
        return View();
    }

    [HttpGet]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Assistant()
    {
        ViewData["Title"] = "AI Study Assistant";
        return View();
    }

    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
