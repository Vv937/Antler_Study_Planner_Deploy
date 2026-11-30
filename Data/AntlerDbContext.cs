using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using WebApplication1.Models;
using WebApplication1.Security;

namespace WebApplication1.Data;

public abstract class AntlerDbContext(
    DbContextOptions options,
    CurrentUserContext currentUser) : IdentityDbContext<AntlerUser>(options), IDataProtectionKeyContext
{
    protected string? CurrentUserId => currentUser.UserId;

    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; } = null!;
    public DbSet<Assessment> Assessments => Set<Assessment>();
    public DbSet<AssessmentDraft> AssessmentDrafts => Set<AssessmentDraft>();
    public DbSet<StudyDocument> StudyDocuments => Set<StudyDocument>();
    public DbSet<CalendarEvent> CalendarEvents => Set<CalendarEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<DataProtectionKey>().ToTable("DataProtectionKeys");

        var draft = modelBuilder.Entity<AssessmentDraft>();
        draft.HasKey(item => item.AssessmentId);
        draft.Property(item => item.AssessmentId).ValueGeneratedNever();
        draft.Property(item => item.Content).HasMaxLength(2_000_000);
        draft.Property(item => item.Revision).IsConcurrencyToken();
        draft.Property(item => item.OwnerId).HasMaxLength(450);
        draft.HasIndex(item => item.OwnerId);
        draft.HasQueryFilter(item => CurrentUserId != null && item.OwnerId == CurrentUserId);
        draft.HasOne<Assessment>().WithOne()
            .HasForeignKey<AssessmentDraft>(item => item.AssessmentId)
            .OnDelete(DeleteBehavior.Cascade);

        var document = modelBuilder.Entity<StudyDocument>();
        document.Property(item => item.ClientId).HasMaxLength(120);
        document.Property(item => item.OwnerId).HasMaxLength(450);
        document.Property(item => item.Title).HasMaxLength(120);
        document.Property(item => item.Content).HasMaxLength(2_000_000);
        document.Property(item => item.PlainText).HasMaxLength(2_000_000);
        document.Property(item => item.Revision).IsConcurrencyToken();
        document.HasIndex(item => item.AssessmentId).IsUnique()
            .HasFilter("\"AssessmentId\" IS NOT NULL");
        document.HasIndex(item => item.ClientId).IsUnique()
            .HasFilter("\"ClientId\" IS NOT NULL");
        document.HasOne<Assessment>().WithOne()
            .HasForeignKey<StudyDocument>(item => item.AssessmentId)
            .OnDelete(DeleteBehavior.Cascade);
        document.HasIndex(item => item.OwnerId);
        document.HasQueryFilter(item => CurrentUserId != null && item.OwnerId == CurrentUserId);

        var assessment = modelBuilder.Entity<Assessment>();
        assessment.Property(item => item.OwnerId).HasMaxLength(450);
        assessment.HasIndex(item => item.OwnerId);
        assessment.HasQueryFilter(item => CurrentUserId != null && item.OwnerId == CurrentUserId);

        var calendarEvent = modelBuilder.Entity<CalendarEvent>();
        calendarEvent.Property(item => item.OwnerId).HasMaxLength(450);
        calendarEvent.Property(item => item.Title).HasMaxLength(120);
        calendarEvent.Property(item => item.Description).HasMaxLength(2000);
        calendarEvent.Property(item => item.Category).HasMaxLength(40);
        calendarEvent.Property(item => item.ModuleName).HasMaxLength(100);
        calendarEvent.Property(item => item.StartAt).HasColumnType("timestamp without time zone");
        calendarEvent.Property(item => item.EndAt).HasColumnType("timestamp without time zone");
        calendarEvent.HasOne<Assessment>().WithMany()
            .HasForeignKey(item => item.AssessmentId)
            .OnDelete(DeleteBehavior.SetNull);
        calendarEvent.HasIndex(item => item.OwnerId);
        calendarEvent.HasQueryFilter(item => CurrentUserId != null && item.OwnerId == CurrentUserId);
    }
}
