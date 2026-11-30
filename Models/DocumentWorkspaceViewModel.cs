namespace WebApplication1.Models;

public sealed class DocumentWorkspaceViewModel
{
    public int? AssessmentId { get; init; }
    public int? InitialDocumentId { get; init; }
}

public sealed class DocumentCreateRequest
{
    public string? ClientId { get; init; }
    public int? AssessmentId { get; init; }
    public string? Title { get; init; }
    public string? Content { get; init; }
}

public sealed class DocumentSaveRequest
{
    public string? Title { get; init; }
    public string? Content { get; init; }
    public int Revision { get; init; }
    public int WritingSpeedWordsPerHour { get; init; }
    public int ProofreadingPercent { get; init; }
    public int AvailableHoursPerDay { get; init; }
}
