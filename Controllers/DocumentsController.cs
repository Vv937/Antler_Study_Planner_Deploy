using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using WebApplication1.Data;
using WebApplication1.Models;
using WebApplication1.Security;

namespace WebApplication1.Controllers;

[Authorize]
public sealed class DocumentsController(
    StudyflowDbContext db,
    ILogger<DocumentsController> logger) : Controller
{
    [HttpGet("/Documents")]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public async Task<IActionResult> Index(int? assessmentId, CancellationToken cancellationToken)
    {
        int? initialDocumentId = null;
        if (assessmentId is int id)
        {
            var userId = User.GetRequiredUserId();
            if (!await db.Assessments.AnyAsync(
                    item => item.Id == id && item.OwnerId == userId, cancellationToken))
                return NotFound("Assessment not found. Return to the dashboard and choose another assessment.");
            initialDocumentId = await db.StudyDocuments
                .Where(item => item.AssessmentId == id && item.OwnerId == userId)
                .Select(item => (int?)item.Id)
                .SingleOrDefaultAsync(cancellationToken);
        }

        return View("~/Views/Documents/Index.cshtml", new DocumentWorkspaceViewModel
        {
            AssessmentId = assessmentId,
            InitialDocumentId = initialDocumentId
        });
    }

    [HttpGet("/Documents/Library")]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public async Task<IActionResult> Library(CancellationToken cancellationToken)
    {
        var userId = User.GetRequiredUserId();
        var documents = (await db.StudyDocuments.AsNoTracking()
                .Where(item => item.OwnerId == userId).ToListAsync(cancellationToken))
            .OrderByDescending(item => item.UpdatedAt)
            .ToList();
        var assessments = await db.Assessments.AsNoTracking().Where(item => item.OwnerId == userId)
            .ToDictionaryAsync(item => item.Id, cancellationToken);

        return Ok(documents.Select(document =>
        {
            assessments.TryGetValue(document.AssessmentId ?? 0, out var assessment);
            return new
            {
                id = document.Id,
                clientId = document.ClientId,
                assessmentId = document.AssessmentId,
                title = document.Title,
                content = document.Content,
                plainText = document.PlainText,
                wordCount = document.WordCount,
                revision = document.Revision,
                writingSpeedWordsPerHour = document.WritingSpeedWordsPerHour,
                proofreadingPercent = document.ProofreadingPercent,
                availableHoursPerDay = document.AvailableHoursPerDay,
                updatedAt = document.UpdatedAt,
                assessment = assessment is null ? null : new
                {
                    id = assessment.Id,
                    title = assessment.Title,
                    moduleName = assessment.ModuleName,
                    deadline = assessment.Deadline.ToString("yyyy-MM-dd"),
                    targetWords = assessment.TargetWordCount,
                    currentWords = document.WordCount
                }
            };
        }));
    }

    [HttpPost("/Documents/Library")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([FromBody] DocumentCreateRequest? request, CancellationToken cancellationToken)
    {
        var userId = User.GetRequiredUserId();
        if (request is null || request.Content is null || request.Title is null)
            return BadRequest(new { message = "Document title and content are required." });
        if (request.Title.Length > 120 || request.Content.Length > 2_000_000)
            return BadRequest(new { message = "Document title or content exceeds the supported size." });
        if (request.ClientId is { Length: > 120 })
            return BadRequest(new { message = "The document identifier is invalid." });

        if (!string.IsNullOrWhiteSpace(request.ClientId))
        {
            var importedDocument = await db.StudyDocuments.SingleOrDefaultAsync(
                item => item.ClientId == request.ClientId && item.OwnerId == userId, cancellationToken);
            if (importedDocument is not null) return Ok(new { id = importedDocument.Id });
        }

        if (request.AssessmentId is int assessmentId)
        {
            var document = await GetOrCreateAssessmentDocumentAsync(assessmentId, cancellationToken);
            if (document is null) return NotFound(new { message = "This assessment no longer exists." });
            return Ok(new { id = document.Id });
        }

        var plainText = DocumentTextMetrics.ExtractPlainText(request.Content);
        var standalone = new StudyDocument
        {
            OwnerId = userId,
            ClientId = string.IsNullOrWhiteSpace(request.ClientId) ? null : request.ClientId,
            Title = request.Title.Trim().Length == 0 ? "Untitled document" : request.Title.Trim(),
            Content = request.Content,
            PlainText = plainText,
            WordCount = WritingTextMetrics.CountWords(plainText),
            Revision = 1,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.StudyDocuments.Add(standalone);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (!string.IsNullOrWhiteSpace(request.ClientId))
        {
            logger.LogInformation(exception, "A document import was already persisted");
            db.ChangeTracker.Clear();
            var imported = await db.StudyDocuments.SingleOrDefaultAsync(
                item => item.ClientId == request.ClientId && item.OwnerId == userId, cancellationToken);
            if (imported is not null) return Ok(new { id = imported.Id });
            return Conflict(new { message = "That document identifier is already in use. Reload and retry the import." });
        }

        return Ok(new { id = standalone.Id });
    }

    [HttpPut("/Documents/Library/{id:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(int id, [FromBody] DocumentSaveRequest? request, CancellationToken cancellationToken)
    {
        var userId = User.GetRequiredUserId();
        if (request is null || request.Title is null || request.Content is null)
            return BadRequest(new { message = "Document title and content are required." });
        if (request.Title.Length > 120 || request.Content.Length > 2_000_000)
            return BadRequest(new { message = "Document title or content exceeds the supported size." });
        if (request.Revision < 1 || request.WritingSpeedWordsPerHour is < 1 or > 10_000
            || request.ProofreadingPercent is < 0 or > 100 || request.AvailableHoursPerDay is < 1 or > 24)
            return BadRequest(new { message = "Check the document revision and planning settings." });

        var document = await db.StudyDocuments.SingleOrDefaultAsync(
            item => item.Id == id && item.OwnerId == userId, cancellationToken);
        if (document is null) return NotFound(new { message = "This document no longer exists." });
        if (document.Revision != request.Revision)
            return Conflict(new { message = "This document changed in another session. Reload it before saving to avoid overwriting newer content." });

        document.Title = request.Title.Trim().Length == 0 ? "Untitled document" : request.Title.Trim();
        document.Content = request.Content;
        document.PlainText = DocumentTextMetrics.ExtractPlainText(request.Content);
        document.WordCount = WritingTextMetrics.CountWords(document.PlainText);
        document.WritingSpeedWordsPerHour = request.WritingSpeedWordsPerHour;
        document.ProofreadingPercent = request.ProofreadingPercent;
        document.AvailableHoursPerDay = request.AvailableHoursPerDay;
        document.Revision++;
        document.UpdatedAt = DateTimeOffset.UtcNow;

        if (document.AssessmentId is int assessmentId)
        {
            var assessment = await db.Assessments.SingleOrDefaultAsync(
                item => item.Id == assessmentId && item.OwnerId == userId, cancellationToken);
            if (assessment is null) return NotFound(new { message = "This document's assessment no longer exists." });
            assessment.CurrentWordCount = document.WordCount;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { message = "This document changed in another session. Reload it before saving to avoid overwriting newer content." });
        }
        catch (DbUpdateException exception)
        {
            logger.LogError(exception, "Could not save document {DocumentId}", id);
            return StatusCode(StatusCodes.Status500InternalServerError,
                new { message = "The document could not be saved to the database. Your text remains in the editor; please retry." });
        }

        return Ok(new
        {
            id = document.Id,
            revision = document.Revision,
            wordCount = document.WordCount,
            updatedAt = document.UpdatedAt
        });
    }

    [HttpDelete("/Documents/Library/{id:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var userId = User.GetRequiredUserId();
        var document = await db.StudyDocuments.SingleOrDefaultAsync(
            item => item.Id == id && item.OwnerId == userId, cancellationToken);
        if (document is null) return NotFound(new { message = "This document no longer exists." });
        if (document.AssessmentId is not null)
            return Conflict(new { message = "Assessment documents cannot be deleted here. Delete the assessment to remove its associated document." });

        db.StudyDocuments.Remove(document);
        await db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    private async Task<StudyDocument?> GetOrCreateAssessmentDocumentAsync(int assessmentId, CancellationToken cancellationToken)
    {
        var userId = User.GetRequiredUserId();
        var assessment = await db.Assessments.SingleOrDefaultAsync(
            item => item.Id == assessmentId && item.OwnerId == userId, cancellationToken);
        if (assessment is null) return null;

        var existing = await db.StudyDocuments.SingleOrDefaultAsync(
            item => item.AssessmentId == assessmentId && item.OwnerId == userId, cancellationToken);
        if (existing is not null) return existing;

        var legacyDraft = await db.AssessmentDrafts.AsNoTracking().SingleOrDefaultAsync(
            item => item.AssessmentId == assessmentId && item.OwnerId == userId, cancellationToken);
        var content = DocumentTextMetrics.PlainTextToHtml(legacyDraft?.Content);
        var plainText = DocumentTextMetrics.ExtractPlainText(content);
        var document = new StudyDocument
        {
            OwnerId = userId,
            AssessmentId = assessmentId,
            Title = assessment.Title,
            Content = content,
            PlainText = plainText,
            WordCount = WritingTextMetrics.CountWords(plainText),
            Revision = 1,
            WritingSpeedWordsPerHour = legacyDraft?.WritingSpeedWordsPerHour ?? 300,
            ProofreadingPercent = legacyDraft?.ProofreadingPercent ?? 15,
            AvailableHoursPerDay = legacyDraft?.AvailableHoursPerDay ?? 2,
            UpdatedAt = legacyDraft?.UpdatedAt ?? DateTimeOffset.UtcNow
        };
        assessment.CurrentWordCount = document.WordCount;
        db.StudyDocuments.Add(document);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return document;
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            var concurrentDocument = await db.StudyDocuments.SingleOrDefaultAsync(
                item => item.AssessmentId == assessmentId && item.OwnerId == userId, cancellationToken);
            if (concurrentDocument is not null) return concurrentDocument;
            throw;
        }
    }
}
