namespace WebApplication1.Models;

public sealed class StudyDocument
{
    public int Id { get; set; }
    public string? OwnerId { get; set; }
    public string? ClientId { get; set; }
    public int? AssessmentId { get; set; }
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public string PlainText { get; set; } = "";
    public int WordCount { get; set; }
    public int Revision { get; set; }
    public int WritingSpeedWordsPerHour { get; set; } = 300;
    public int ProofreadingPercent { get; set; } = 15;
    public int AvailableHoursPerDay { get; set; } = 2;
    public DateTimeOffset UpdatedAt { get; set; }
}
