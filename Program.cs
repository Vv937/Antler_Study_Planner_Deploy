using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using WebApplication1.Data;
using WebApplication1.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using WebApplication1.Security;

var builder = WebApplication.CreateBuilder(args);
var configuredStudyflowConnection = builder.Configuration.GetConnectionString("Studyflow");
if (builder.Environment.IsEnvironment("Testing"))
{
    if (string.IsNullOrWhiteSpace(configuredStudyflowConnection))
        throw new InvalidOperationException(
            "Testing requires an explicitly configured disposable SQLite database.");

    var testConnection = new SqliteConnectionStringBuilder(configuredStudyflowConnection);
    if (testConnection.DataSource == ":memory:" || !Path.IsPathRooted(testConnection.DataSource))
        throw new InvalidOperationException(
            "Testing requires a file-based SQLite database under a unique temporary antler-test-* directory.");

    var testDatabaseDirectory = Path.GetDirectoryName(Path.GetFullPath(testConnection.DataSource));
    var temporaryDirectory = Path.GetFullPath(Path.GetTempPath());
    var relativeTestDirectory = testDatabaseDirectory is null
        ? ".."
        : Path.GetRelativePath(temporaryDirectory, testDatabaseDirectory);
    if (testDatabaseDirectory is null
        || relativeTestDirectory == "."
        || relativeTestDirectory == ".."
        || relativeTestDirectory.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
        || Path.IsPathRooted(relativeTestDirectory)
        || !Path.GetFileName(testDatabaseDirectory).StartsWith("antler-test-", StringComparison.Ordinal))
    {
        throw new InvalidOperationException(
            "Testing requires a file-based SQLite database under a unique temporary antler-test-* directory.");
    }
}

var connectionBuilder = new SqliteConnectionStringBuilder(
    configuredStudyflowConnection ?? "Data Source=App_Data/studyflow.db");
if (builder.Environment.IsProduction()
    && (connectionBuilder.DataSource == ":memory:" || !Path.IsPathRooted(connectionBuilder.DataSource)))
{
    throw new InvalidOperationException(
        "Production requires an absolute SQLite path on persistent storage or an explicitly configured database.");
}
if (connectionBuilder.DataSource != ":memory:" && !Path.IsPathRooted(connectionBuilder.DataSource))
    connectionBuilder.DataSource = Path.Combine(builder.Environment.ContentRootPath, connectionBuilder.DataSource);
var databaseDirectory = Path.GetDirectoryName(connectionBuilder.DataSource);
if (!string.IsNullOrEmpty(databaseDirectory)) Directory.CreateDirectory(databaseDirectory);

// Add services to the container.
builder.Services.AddControllersWithViews(options =>
    options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
builder.Services.AddAntiforgery(options => options.HeaderName = "RequestVerificationToken");
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<CurrentUserContext>();
builder.Services.AddDbContext<StudyflowDbContext>(options =>
    options.UseSqlite(connectionBuilder.ToString()));
builder.Services.AddDbContext<AuthDbContext>(options =>
    options.UseSqlite(connectionBuilder.ToString()));
builder.Services.AddIdentity<AntlerUser, IdentityRole>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.Password.RequiredLength = 12;
        options.Password.RequiredUniqueChars = 4;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.AllowedForNewUsers = true;
        options.SignIn.RequireConfirmedAccount = false;
    })
    .AddEntityFrameworkStores<AuthDbContext>()
    .AddDefaultTokenProviders();
builder.Services.AddScoped<IUserClaimsPrincipalFactory<AntlerUser>, AntlerClaimsPrincipalFactory>();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "Antler.Auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
    options.Cookie.Path = "/";
    options.ExpireTimeSpan = TimeSpan.FromDays(14);
    options.SlidingExpiration = true;
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/Login";
});
builder.Services.AddAuthorization(options =>
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 12,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

var keyPath = builder.Configuration["DataProtection:KeyPath"];
if (builder.Environment.IsProduction() && string.IsNullOrWhiteSpace(keyPath))
    throw new InvalidOperationException("Production requires DataProtection:KeyPath on persistent storage.");
keyPath ??= Path.Combine(builder.Environment.ContentRootPath, ".keys");
if (!Path.IsPathRooted(keyPath))
    throw new InvalidOperationException("DataProtection:KeyPath must be an absolute path.");
Directory.CreateDirectory(keyPath);
builder.Services.AddDataProtection()
    .SetApplicationName("Antler")
    .SetDefaultKeyLifetime(TimeSpan.FromDays(90))
    .PersistKeysToFileSystem(new DirectoryInfo(keyPath));

var googleClientId = builder.Configuration["Authentication:Google:ClientId"];
var googleClientSecret = builder.Configuration["Authentication:Google:ClientSecret"];
if (!string.IsNullOrWhiteSpace(googleClientId) && !string.IsNullOrWhiteSpace(googleClientSecret))
{
    builder.Services.AddAuthentication()
        .AddGoogle(options =>
        {
            options.ClientId = googleClientId;
            options.ClientSecret = googleClientSecret;
            options.CallbackPath = "/signin-google";
            options.ClaimActions.MapJsonKey("email_verified", "email_verified");
            options.ClaimActions.MapJsonKey("email_verified", "verified_email");
            options.Events.OnRemoteFailure = context =>
            {
                context.HandleResponse();
                context.Response.Redirect("/Account/ExternalLoginFailure");
                return Task.CompletedTask;
            };
        });
}

var app = builder.Build();

// Create the initial SQLite schema on first run. This keeps setup simple for the project.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<StudyflowDbContext>();
    db.Database.EnsureCreated();
    // EnsureCreated does not add tables to an existing database. This additive
    // statement safely introduces drafts without changing or replacing assessments.
    db.Database.ExecuteSqlRaw("""
        CREATE TABLE IF NOT EXISTS "AssessmentDrafts" (
            "AssessmentId" INTEGER NOT NULL CONSTRAINT "PK_AssessmentDrafts" PRIMARY KEY,
            "Content" TEXT NOT NULL,
            "Revision" INTEGER NOT NULL,
            "WritingSpeedWordsPerHour" INTEGER NOT NULL,
            "ProofreadingPercent" INTEGER NOT NULL,
            "AvailableHoursPerDay" INTEGER NOT NULL,
            "UpdatedAt" TEXT NOT NULL,
            CONSTRAINT "FK_AssessmentDrafts_Assessments_AssessmentId"
                FOREIGN KEY ("AssessmentId") REFERENCES "Assessments" ("Id") ON DELETE CASCADE
        );
        """);
    db.Database.ExecuteSqlRaw("""
        CREATE TABLE IF NOT EXISTS "CalendarEvents" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_CalendarEvents" PRIMARY KEY AUTOINCREMENT,
            "Title" TEXT NOT NULL,
            "Description" TEXT NOT NULL,
            "StartAt" TEXT NOT NULL,
            "EndAt" TEXT NOT NULL,
            "IsAllDay" INTEGER NOT NULL,
            "Category" TEXT NOT NULL,
            "ModuleName" TEXT NULL,
            "AssessmentId" INTEGER NULL,
            CONSTRAINT "FK_CalendarEvents_Assessments_AssessmentId"
                FOREIGN KEY ("AssessmentId") REFERENCES "Assessments" ("Id") ON DELETE SET NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_CalendarEvents_AssessmentId"
            ON "CalendarEvents" ("AssessmentId");
        """);
    db.Database.ExecuteSqlRaw("""
        CREATE TABLE IF NOT EXISTS "StudyDocuments" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_StudyDocuments" PRIMARY KEY AUTOINCREMENT,
            "ClientId" TEXT NULL,
            "AssessmentId" INTEGER NULL,
            "Title" TEXT NOT NULL,
            "Content" TEXT NOT NULL,
            "PlainText" TEXT NOT NULL,
            "WordCount" INTEGER NOT NULL,
            "Revision" INTEGER NOT NULL,
            "WritingSpeedWordsPerHour" INTEGER NOT NULL,
            "ProofreadingPercent" INTEGER NOT NULL,
            "AvailableHoursPerDay" INTEGER NOT NULL,
            "UpdatedAt" TEXT NOT NULL,
            CONSTRAINT "FK_StudyDocuments_Assessments_AssessmentId"
                FOREIGN KEY ("AssessmentId") REFERENCES "Assessments" ("Id") ON DELETE CASCADE
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_StudyDocuments_AssessmentId"
            ON "StudyDocuments" ("AssessmentId") WHERE "AssessmentId" IS NOT NULL;
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_StudyDocuments_ClientId"
            ON "StudyDocuments" ("ClientId") WHERE "ClientId" IS NOT NULL;
        """);

    await OwnershipSchemaUpgrade.ApplyAsync(db);

    var assessments = await db.Assessments.IgnoreQueryFilters().ToListAsync();
    var existingDocuments = await db.StudyDocuments
        .IgnoreQueryFilters()
        .Where(item => item.AssessmentId != null)
        .ToDictionaryAsync(item => item.AssessmentId!.Value);
    var legacyDrafts = await db.AssessmentDrafts.IgnoreQueryFilters()
        .ToDictionaryAsync(item => item.AssessmentId);
    foreach (var assessment in assessments)
    {
        if (existingDocuments.ContainsKey(assessment.Id)) continue;
        legacyDrafts.TryGetValue(assessment.Id, out var legacyDraft);
        var content = DocumentTextMetrics.PlainTextToHtml(legacyDraft?.Content);
        var plainText = DocumentTextMetrics.ExtractPlainText(content);
        db.StudyDocuments.Add(new StudyDocument
        {
            OwnerId = assessment.OwnerId,
            AssessmentId = assessment.Id,
            Title = assessment.Title,
            Content = content,
            PlainText = plainText,
            WordCount = WritingTextMetrics.CountWords(plainText),
            Revision = 1,
            WritingSpeedWordsPerHour = legacyDraft?.WritingSpeedWordsPerHour ?? 300,
            ProofreadingPercent = legacyDraft?.ProofreadingPercent ?? 15,
            AvailableHoursPerDay = legacyDraft?.AvailableHoursPerDay ?? 2,
            UpdatedAt = legacyDraft?.UpdatedAt ?? DateTimeOffset.UtcNow
        });
        assessment.CurrentWordCount = WritingTextMetrics.CountWords(plainText);
    }
    if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync();

    var authDb = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
    await authDb.Database.MigrateAsync();
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseForwardedHeaders();
app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/healthz", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();

public partial class Program;
