using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using WebApplication1.Data;
using WebApplication1.Models;
using WebApplication1.Security;

namespace WebApplication1.Controllers;

[Authorize]
public sealed class AssessmentsController(StudyflowDbContext db, ILogger<AssessmentsController> logger) : Controller
{
    [HttpGet("/Assessments/AiContext")]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public async Task<IActionResult> AiContext([FromQuery] string? localDate, CancellationToken cancellationToken)
    {
        var userId = User.GetRequiredUserId();
        var today = DateOnly.TryParseExact(localDate, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var browserDate)
            ? browserDate
            : DateOnly.FromDateTime(DateTime.Now);
        var assessments = await db.Assessments
            .AsNoTracking()
            .Where(item => item.OwnerId == userId)
            .OrderBy(item => item.Deadline)
            .ToListAsync(cancellationToken);
        var calendarEvents = await db.CalendarEvents
            .AsNoTracking()
            .Where(item => item.OwnerId == userId)
            .OrderBy(item => item.StartAt)
            .ToListAsync(cancellationToken);
        var assessmentsById = assessments.ToDictionary(item => item.Id);

        return Ok(new
        {
            currentDate = today.ToString("yyyy-MM-dd"),
            assessments = assessments.Select(item =>
            {
                var remainingWords = Math.Max(0, item.TargetWordCount - item.CurrentWordCount);
                var completion = item.TargetWordCount > 0
                    ? (int)Math.Round(Math.Clamp((double)item.CurrentWordCount / item.TargetWordCount * 100, 0, 100))
                    : 0;
                var daysRemaining = item.Deadline.DayNumber - today.DayNumber;
                return new
                {
                    id = item.Id,
                    title = item.Title,
                    moduleName = item.ModuleName,
                    deadline = item.Deadline.ToString("yyyy-MM-dd"),
                    priority = item.Priority,
                    status = item.Status,
                    targetWords = item.TargetWordCount,
                    currentWords = item.CurrentWordCount,
                    remainingWords,
                    completionPercentage = completion,
                    daysRemaining,
                    overdue = item.Status != "Completed" && daysRemaining < 0
                };
            }),
            events = calendarEvents.Select(item =>
            {
                assessmentsById.TryGetValue(item.AssessmentId ?? 0, out var relatedAssessment);
                return new
                {
                    id = item.Id,
                    title = item.Title,
                    description = item.Description,
                    category = item.Category,
                    startAt = item.StartAt.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
                    endAt = item.EndAt.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
                    startDate = item.StartAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    endDate = item.EndAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    isAllDay = item.IsAllDay,
                    moduleName = item.ModuleName,
                    assessmentId = item.AssessmentId,
                    relatedAssessment = relatedAssessment is null ? null : new
                    {
                        id = relatedAssessment.Id,
                        title = relatedAssessment.Title,
                        moduleName = relatedAssessment.ModuleName,
                        deadline = relatedAssessment.Deadline.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    }
                };
            })
        });
    }

    [HttpGet]
    public async Task<IActionResult> Create()
    {
        var userId = User.GetRequiredUserId();
        return View("~/Views/Home/Index.cshtml", new DashboardViewModel
        {
            Assessments = await db.Assessments.AsNoTracking().Where(item => item.OwnerId == userId)
                .OrderBy(item => item.Deadline).ToListAsync(),
            ShowAssessmentForm = true
        });
    }

    [HttpGet("/Assessments/Workspace/{id:int}")]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public async Task<IActionResult> Workspace(int id, CancellationToken cancellationToken)
    {
        var userId = User.GetRequiredUserId();
        if (!await db.Assessments.AnyAsync(item => item.Id == id && item.OwnerId == userId, cancellationToken))
            return NotFound();
        return Redirect($"/Documents?assessmentId={id}");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save([Bind(Prefix = "AssessmentForm")] AssessmentFormModel form)
    {
        var userId = User.GetRequiredUserId();
        Assessment? assessment = null;
        if (form.Id is int id)
        {
            assessment = await db.Assessments.SingleOrDefaultAsync(item => item.Id == id && item.OwnerId == userId);
            if (assessment is null) return NotFound();
        }

        if (!ModelState.IsValid)
        {
            var assessments = await db.Assessments.AsNoTracking().Where(item => item.OwnerId == userId)
                .OrderBy(item => item.Deadline).ToListAsync();
            return View("~/Views/Home/Index.cshtml", new DashboardViewModel
            {
                Assessments = assessments,
                AssessmentForm = form,
                ShowAssessmentForm = true
            });
        }

        var isNewAssessment = assessment is null;
        assessment ??= new Assessment { OwnerId = userId };
        var previousTitle = assessment.Title;
        assessment.Title = form.Title.Trim();
        assessment.ModuleName = form.ModuleName.Trim();
        assessment.Deadline = form.Deadline!.Value;
        assessment.TargetWordCount = form.TargetWordCount;
        assessment.Priority = form.Priority;
        assessment.Status = form.Status;

        if (isNewAssessment) db.Assessments.Add(assessment);
        else
        {
            var linkedDocument = await db.StudyDocuments.SingleOrDefaultAsync(
                item => item.AssessmentId == assessment.Id && item.OwnerId == userId);
            if (linkedDocument is not null && linkedDocument.Title == previousTitle)
                linkedDocument.Title = assessment.Title;
        }
        await db.SaveChangesAsync();
        TempData["AssessmentMessage"] = form.Id.HasValue ? "Assessment updated." : "Assessment created.";
        logger.LogInformation("Assessment {AssessmentId} saved", assessment.Id);
        return RedirectToAction("Index", "Home");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var userId = User.GetRequiredUserId();
        var assessment = await db.Assessments.SingleOrDefaultAsync(item => item.Id == id && item.OwnerId == userId);
        if (assessment is null) return NotFound();

        db.Assessments.Remove(assessment);
        await db.SaveChangesAsync();
        TempData["AssessmentMessage"] = "Assessment deleted.";
        logger.LogInformation("Assessment {AssessmentId} deleted", id);
        return RedirectToAction("Index", "Home");
    }

}
