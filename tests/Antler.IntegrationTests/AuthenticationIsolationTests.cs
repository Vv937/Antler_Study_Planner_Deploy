using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.WebUtilities;
using WebApplication1.Data;
using Xunit;

namespace Antler.IntegrationTests;

public sealed class AuthenticationIsolationTests
{
    [Fact]
    public async Task Accounts_are_isolated_and_authentication_survives_restart()
    {
        var testDirectory = Path.Combine(Path.GetTempPath(), $"antler-test-isolation-{Guid.NewGuid():N}");
        Directory.CreateDirectory(testDirectory);
        var databasePath = Path.Combine(testDirectory, "studyflow.db");

        try
        {
            await CreateLegacyDatabaseAsync(databasePath);
            var aliceCookies = new CookieContainer();
            int aliceAssessmentId;
            int aliceDocumentId;
            int aliceEventId;

            using (var app = new AntlerFactory(testDirectory))
            using (var alice = CreateClient(app, aliceCookies))
            {
                await RegisterAsync(alice, "alice@example.test", "Alice Student");
                await AssertLegacyRecordsRemainUnownedAsync(databasePath);
                await LogoutAsync(alice);
                await LoginAsync(alice, "alice@example.test");

                aliceAssessmentId = await CreateAssessmentAsync(alice, "Alice assessment");
                aliceDocumentId = await CreateDocumentAsync(alice, "Alice document", "Alice private draft");
                aliceEventId = await CreateCalendarEventAsync(alice, "Alice study session");

                using var aiContext = await alice.GetAsync("/Assessments/AiContext");
                aiContext.EnsureSuccessStatusCode();
                var aliceContext = await aiContext.Content.ReadAsStringAsync();
                Assert.Contains("Alice assessment", aliceContext);
                Assert.DoesNotContain("Legacy assessment", aliceContext);

                using var restartedApp = new AntlerFactory(testDirectory);
                using var restartedAlice = CreateClient(restartedApp, aliceCookies);
                using var dashboard = await restartedAlice.GetAsync("/");
                Assert.Equal(HttpStatusCode.OK, dashboard.StatusCode);
                Assert.Contains("Alice Student", await dashboard.Content.ReadAsStringAsync());
            }

            using (var app = new AntlerFactory(testDirectory))
            using (var alice = CreateClient(app, aliceCookies))
            {
                await LogoutAsync(alice);
                using var blocked = await alice.GetAsync("/Documents/Library");
                Assert.Equal(HttpStatusCode.Redirect, blocked.StatusCode);
                Assert.Contains("/Account/Login", blocked.Headers.Location?.ToString());

                using var bob = CreateClient(app, new CookieContainer());
                await RegisterAsync(bob, "bob@example.test", "Bob Student");
                var bobAssessmentId = await CreateAssessmentAsync(bob, "Bob assessment");
                await CreateDocumentAsync(bob, "Bob document", "Bob private draft");
                await CreateCalendarEventAsync(bob, "Bob study session");

                using var libraryResponse = await bob.GetAsync("/Documents/Library");
                libraryResponse.EnsureSuccessStatusCode();
                var library = await libraryResponse.Content.ReadAsStringAsync();
                Assert.Contains("Bob document", library);
                Assert.DoesNotContain("Alice document", library);
                Assert.DoesNotContain("Legacy assessment", library);

                using var eventsResponse = await bob.GetAsync("/Calendar/Events");
                eventsResponse.EnsureSuccessStatusCode();
                var calendar = await eventsResponse.Content.ReadAsStringAsync();
                Assert.Contains("Bob study session", calendar);
                Assert.DoesNotContain("Alice study session", calendar);

                using var aiResponse = await bob.GetAsync("/Assessments/AiContext");
                aiResponse.EnsureSuccessStatusCode();
                var bobContext = await aiResponse.Content.ReadAsStringAsync();
                Assert.Contains("Bob assessment", bobContext);
                Assert.DoesNotContain("Alice assessment", bobContext);
                Assert.DoesNotContain("Legacy assessment", bobContext);

                using var documentWorkspace = await bob.GetAsync("/Documents");
                var antiforgeryToken = ExtractAntiforgeryToken(await documentWorkspace.Content.ReadAsStringAsync());
                using var crossUserDocumentUpdate = await SendJsonAsync(bob, HttpMethod.Put,
                    $"/Documents/Library/{aliceDocumentId}",
                    new { title = "Tampered", content = "Tampered", revision = 1,
                        writingSpeedWordsPerHour = 300, proofreadingPercent = 15, availableHoursPerDay = 2 },
                    antiforgeryToken);
                Assert.Equal(HttpStatusCode.NotFound, crossUserDocumentUpdate.StatusCode);

                using var crossUserDocumentDelete = await DeleteWithTokenAsync(
                    bob, $"/Documents/Library/{aliceDocumentId}", antiforgeryToken);
                Assert.Equal(HttpStatusCode.NotFound, crossUserDocumentDelete.StatusCode);

                using var assessmentPage = await bob.GetAsync("/");
                var assessmentToken = ExtractAntiforgeryToken(await assessmentPage.Content.ReadAsStringAsync());
                using var crossUserAssessmentUpdate = await PostFormAsync(bob, "/Assessments/Save", assessmentToken,
                    new Dictionary<string, string>
                    {
                        ["AssessmentForm.Id"] = aliceAssessmentId.ToString(),
                        ["AssessmentForm.Title"] = "Tampered assessment",
                        ["AssessmentForm.ModuleName"] = "Test",
                        ["AssessmentForm.Deadline"] = "2027-01-30",
                        ["AssessmentForm.TargetWordCount"] = "100",
                        ["AssessmentForm.Priority"] = "Medium",
                        ["AssessmentForm.Status"] = "In progress"
                    });
                Assert.Equal(HttpStatusCode.NotFound, crossUserAssessmentUpdate.StatusCode);

                using var crossUserAssessmentDelete = await PostFormAsync(bob,
                    $"/Assessments/Delete?id={aliceAssessmentId}", assessmentToken);
                Assert.Equal(HttpStatusCode.NotFound, crossUserAssessmentDelete.StatusCode);

                using var crossUserCalendarDelete = await DeleteWithTokenAsync(
                    bob, $"/Calendar/Events/{aliceEventId}", ExtractAntiforgeryToken(
                        await (await bob.GetAsync("/Calendar")).Content.ReadAsStringAsync()));
                Assert.Equal(HttpStatusCode.NotFound, crossUserCalendarDelete.StatusCode);

                using var wrongAssessmentWorkspace = await bob.GetAsync($"/Documents?assessmentId={aliceAssessmentId}");
                Assert.Equal(HttpStatusCode.NotFound, wrongAssessmentWorkspace.StatusCode);
                using var ownAssessmentWorkspace = await bob.GetAsync($"/Documents?assessmentId={bobAssessmentId}");
                Assert.Equal(HttpStatusCode.OK, ownAssessmentWorkspace.StatusCode);

                using var bobDashboard = await bob.GetAsync("/");
                var bobDashboardContent = await bobDashboard.Content.ReadAsStringAsync();
                Assert.DoesNotContain("Alice assessment", bobDashboardContent);
                Assert.Contains("Bob assessment", bobDashboardContent);

                using var unauthenticated = CreateClient(app, new CookieContainer());
                using var blockedDashboard = await unauthenticated.GetAsync("/");
                Assert.Equal(HttpStatusCode.Redirect, blockedDashboard.StatusCode);
                using var blockedAi = await unauthenticated.GetAsync("/Assessments/AiContext");
                Assert.Equal(HttpStatusCode.Redirect, blockedAi.StatusCode);
                Assert.Contains("/Account/Login", blockedAi.Headers.Location?.ToString());

                using var csrfPage = await bob.GetAsync("/Calendar");
                var csrfToken = ExtractAntiforgeryToken(await csrfPage.Content.ReadAsStringAsync());
                using var missingCsrf = await SendJsonAsync(bob, HttpMethod.Post, "/Calendar/Events",
                    new { title = "No token", startAt = "2027-01-01T10:00:00",
                        endAt = "2027-01-01T11:00:00", isAllDay = false, category = "Personal event" }, null);
                Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);
                Assert.False(string.IsNullOrWhiteSpace(csrfToken));
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(testDirectory))
                Directory.Delete(testDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task Testing_host_rejects_the_default_application_database()
    {
        using var app = new AntlerFactory(null);
        var exception = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            using var client = app.CreateClient();
            using var response = await client.GetAsync("/healthz");
        });

        Assert.Contains("Testing requires", exception.ToString());
    }

    [Fact]
    public async Task Google_sign_in_creates_one_account_and_logout_clears_the_session()
    {
        var testDirectory = Path.Combine(Path.GetTempPath(), $"antler-test-google-{Guid.NewGuid():N}");
        Directory.CreateDirectory(testDirectory);

        try
        {
            using var app = new AntlerFactory(testDirectory, configureGoogle: true);
            using var client = CreateClient(app, new CookieContainer());

            var firstChallenge = await BeginGoogleLoginAsync(client);
            Assert.Equal("https", firstChallenge.CallbackUri.Scheme);
            Assert.Equal("/signin-google", firstChallenge.CallbackUri.AbsolutePath);
            using var firstLoginResponse = await CompleteGoogleLoginAsync(client, firstChallenge);

            foreach (var path in new[] { "/", "/Documents", "/Calendar" })
            {
                using var response = await client.GetAsync(path);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            using (var scope = app.Services.CreateAsyncScope())
            {
                var authDb = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
                var user = await authDb.Users.SingleAsync();
                Assert.Equal("google.student@example.test", user.Email);
                Assert.Equal("Google Student", user.DisplayName);
                Assert.True(user.EmailConfirmed);
                Assert.Equal(1, await authDb.UserLogins.CountAsync());
            }

            await LogoutAsync(client);
            using (var blocked = await client.GetAsync("/"))
            {
                Assert.Equal(HttpStatusCode.Redirect, blocked.StatusCode);
                Assert.Contains("/Account/Login", blocked.Headers.Location?.ToString());
            }

            var secondChallenge = await BeginGoogleLoginAsync(client);
            using var secondLoginResponse = await CompleteGoogleLoginAsync(client, secondChallenge);
            using var dashboard = await client.GetAsync("/");
            Assert.Equal(HttpStatusCode.OK, dashboard.StatusCode);
            Assert.Contains("Google Student", await dashboard.Content.ReadAsStringAsync());

            using var finalScope = app.Services.CreateAsyncScope();
            var finalAuthDb = finalScope.ServiceProvider.GetRequiredService<AuthDbContext>();
            Assert.Equal(1, await finalAuthDb.Users.CountAsync());
            Assert.Equal(1, await finalAuthDb.UserLogins.CountAsync());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(testDirectory))
                Directory.Delete(testDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task Google_sign_in_does_not_link_an_existing_local_account_by_email()
    {
        var testDirectory = Path.Combine(Path.GetTempPath(), $"antler-test-google-link-{Guid.NewGuid():N}");
        Directory.CreateDirectory(testDirectory);

        try
        {
            using var app = new AntlerFactory(testDirectory, configureGoogle: true);
            using var client = CreateClient(app, new CookieContainer());
            await RegisterAsync(client, "google.student@example.test", "Existing Student");
            await LogoutAsync(client);

            var challenge = await BeginGoogleLoginAsync(client);
            using var providerResponse = await CompleteGoogleLoginAsync(client, challenge);
            Assert.Contains("/Account/Login?error=account", providerResponse.Headers.Location?.ToString());

            using var loginPage = await client.GetAsync(providerResponse.Headers.Location);
            Assert.Contains("automatic account linking is disabled",
                await loginPage.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

            using var scope = app.Services.CreateAsyncScope();
            var authDb = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
            Assert.Equal(1, await authDb.Users.CountAsync());
            Assert.Empty(await authDb.UserLogins.ToListAsync());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(testDirectory))
                Directory.Delete(testDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task Google_sign_in_rejects_an_unverified_email()
    {
        var testDirectory = Path.Combine(Path.GetTempPath(), $"antler-test-google-unverified-{Guid.NewGuid():N}");
        Directory.CreateDirectory(testDirectory);

        try
        {
            using var app = new AntlerFactory(
                testDirectory, configureGoogle: true, googleEmailVerified: false);
            using var client = CreateClient(app, new CookieContainer());

            var challenge = await BeginGoogleLoginAsync(client);
            using var providerResponse = await CompleteGoogleLoginAsync(client, challenge);
            Assert.Contains("/Account/Login?error=external", providerResponse.Headers.Location?.ToString());

            using var scope = app.Services.CreateAsyncScope();
            var authDb = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
            Assert.Empty(await authDb.Users.ToListAsync());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(testDirectory))
                Directory.Delete(testDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task Google_provider_failure_returns_a_generic_login_error()
    {
        var testDirectory = Path.Combine(Path.GetTempPath(), $"antler-test-google-failure-{Guid.NewGuid():N}");
        Directory.CreateDirectory(testDirectory);

        try
        {
            using var app = new AntlerFactory(testDirectory, configureGoogle: true);
            using var client = CreateClient(app, new CookieContainer());

            var challenge = await BeginGoogleLoginAsync(client);
            var failedCallback = $"{challenge.CallbackUri.AbsolutePath}?code=failed-test-code"
                + $"&state={Uri.EscapeDataString(challenge.State)}";
            using var providerFailure = await client.GetAsync(failedCallback);
            Assert.Equal(HttpStatusCode.Redirect, providerFailure.StatusCode);
            Assert.Contains("/Account/ExternalLoginFailure", providerFailure.Headers.Location?.ToString());

            using var loginRedirect = await client.GetAsync(providerFailure.Headers.Location);
            Assert.Contains("/Account/Login?error=external", loginRedirect.Headers.Location?.ToString());
            using var loginPage = await client.GetAsync(loginRedirect.Headers.Location);
            var content = await loginPage.Content.ReadAsStringAsync();
            Assert.Contains("Google sign-in was cancelled or could not be completed", content);
            Assert.DoesNotContain("invalid_grant", content);
            Assert.DoesNotContain("test-google-secret", content);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(testDirectory))
                Directory.Delete(testDirectory, recursive: true);
        }
    }

    private static async Task RegisterAsync(HttpClient client, string email, string displayName)
    {
        using var page = await client.GetAsync("/Account/Register");
        page.EnsureSuccessStatusCode();
        var token = ExtractAntiforgeryToken(await page.Content.ReadAsStringAsync());
        using var response = await PostFormAsync(client, "/Account/Register", token, new Dictionary<string, string>
        {
            ["DisplayName"] = displayName,
            ["Email"] = email,
            ["Password"] = "SecurePassword#A1",
            ["ConfirmPassword"] = "SecurePassword#A1"
        });
        Assert.True(response.StatusCode == HttpStatusCode.Redirect,
            $"Registration for {email} failed with {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    private static async Task LoginAsync(HttpClient client, string email)
    {
        using var page = await client.GetAsync("/Account/Login");
        page.EnsureSuccessStatusCode();
        var token = ExtractAntiforgeryToken(await page.Content.ReadAsStringAsync());
        using var response = await PostFormAsync(client, "/Account/Login", token, new Dictionary<string, string>
        {
            ["Email"] = email,
            ["Password"] = "SecurePassword#A1"
        });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    private static async Task LogoutAsync(HttpClient client)
    {
        using var page = await client.GetAsync("/Account/Manage");
        page.EnsureSuccessStatusCode();
        var token = ExtractAntiforgeryToken(await page.Content.ReadAsStringAsync());
        using var response = await PostFormAsync(client, "/Account/Logout", token);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    private static async Task<int> CreateAssessmentAsync(HttpClient client, string title)
    {
        using var page = await client.GetAsync("/");
        page.EnsureSuccessStatusCode();
        var token = ExtractAntiforgeryToken(await page.Content.ReadAsStringAsync());
        using var response = await PostFormAsync(client, "/Assessments/Save", token, new Dictionary<string, string>
        {
            ["AssessmentForm.Title"] = title,
            ["AssessmentForm.ModuleName"] = "Secure Systems",
            ["AssessmentForm.Deadline"] = "2027-01-30",
            ["AssessmentForm.TargetWordCount"] = "1200",
            ["AssessmentForm.Priority"] = "High",
            ["AssessmentForm.Status"] = "In progress"
        });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        using var ai = await client.GetAsync("/Assessments/AiContext");
        using var document = JsonDocument.Parse(await ai.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("assessments").EnumerateArray()
            .Single(item => item.GetProperty("title").GetString() == title).GetProperty("id").GetInt32();
    }

    private static async Task<int> CreateDocumentAsync(HttpClient client, string title, string content)
    {
        using var page = await client.GetAsync("/Documents");
        page.EnsureSuccessStatusCode();
        var token = ExtractAntiforgeryToken(await page.Content.ReadAsStringAsync());
        using var response = await SendJsonAsync(client, HttpMethod.Post, "/Documents/Library", new
        {
            clientId = Guid.NewGuid().ToString("N"),
            title,
            content
        }, token);
        response.EnsureSuccessStatusCode();
        using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return result.RootElement.GetProperty("id").GetInt32();
    }

    private static async Task<int> CreateCalendarEventAsync(HttpClient client, string title)
    {
        using var page = await client.GetAsync("/Calendar");
        page.EnsureSuccessStatusCode();
        var token = ExtractAntiforgeryToken(await page.Content.ReadAsStringAsync());
        using var response = await SendJsonAsync(client, HttpMethod.Post, "/Calendar/Events", new
        {
            title,
            description = "Private calendar event",
            startAt = "2027-01-03T10:00:00",
            endAt = "2027-01-03T11:00:00",
            isAllDay = false,
            category = "Personal event"
        }, token);
        response.EnsureSuccessStatusCode();
        using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return result.RootElement.GetProperty("id").GetInt32();
    }

    private static async Task<HttpResponseMessage> DeleteWithTokenAsync(
        HttpClient client, string url, string token) =>
        await client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, url)
        {
            Headers = { { "RequestVerificationToken", token } }
        });

    private static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client,
        string url,
        string token,
        Dictionary<string, string>? values = null)
    {
        values ??= [];
        values["__RequestVerificationToken"] = token;
        return await client.PostAsync(url, new FormUrlEncodedContent(values));
    }

    private static async Task<HttpResponseMessage> SendJsonAsync(
        HttpClient client, HttpMethod method, string url, object value, string? token)
    {
        var request = new HttpRequestMessage(method, url);
        request.Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");
        if (token is not null) request.Headers.Add("RequestVerificationToken", token);
        return await client.SendAsync(request);
    }

    private static string ExtractAntiforgeryToken(string html)
    {
        var match = Regex.Match(html,
            "name=\"__RequestVerificationToken\"\\s+type=\"hidden\"\\s+value=\"([^\"]+)\"");
        Assert.True(match.Success, "The page did not render an antiforgery token.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static HttpClient CreateClient(AntlerFactory factory, CookieContainer cookies)
    {
        var handler = new SharedCookieHandler(cookies, factory.Server.CreateHandler());
        return new HttpClient(handler) { BaseAddress = new Uri("https://localhost") };
    }

    private static async Task<GoogleChallenge> BeginGoogleLoginAsync(HttpClient client)
    {
        using var page = await client.GetAsync("/Account/Login");
        page.EnsureSuccessStatusCode();
        var token = ExtractAntiforgeryToken(await page.Content.ReadAsStringAsync());
        using var response = await PostFormAsync(client, "/Account/ExternalLogin", token,
            new Dictionary<string, string> { ["provider"] = "Google" });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.NotNull(response.Headers.Location);

        var query = QueryHelpers.ParseQuery(response.Headers.Location!.Query);
        Assert.Equal("accounts.google.com", response.Headers.Location.Host);
        var callbackUri = new Uri(query["redirect_uri"].ToString());
        return new GoogleChallenge(callbackUri, query["state"].ToString());
    }

    private static async Task<HttpResponseMessage> CompleteGoogleLoginAsync(
        HttpClient client,
        GoogleChallenge challenge)
    {
        var callbackUrl = $"{challenge.CallbackUri.AbsolutePath}?code=successful-test-code"
            + $"&state={Uri.EscapeDataString(challenge.State)}";
        using var providerResponse = await client.GetAsync(callbackUrl);
        Assert.Equal(HttpStatusCode.Redirect, providerResponse.StatusCode);
        Assert.NotNull(providerResponse.Headers.Location);
        Assert.True(
            providerResponse.Headers.Location!.ToString().Contains(
                "/Account/ExternalLoginCallback", StringComparison.Ordinal),
            $"The simulated Google callback was redirected unexpectedly: {providerResponse.Headers.Location}.");

        var applicationResponse = await client.GetAsync(providerResponse.Headers.Location);
        Assert.Equal(HttpStatusCode.Redirect, applicationResponse.StatusCode);
        return applicationResponse;
    }

    private static async Task CreateLegacyDatabaseAsync(string databasePath)
    {
        await using var connection = new SqliteConnection($"Data Source={databasePath}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE "Assessments" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_Assessments" PRIMARY KEY AUTOINCREMENT,
                "Title" TEXT NOT NULL,
                "ModuleName" TEXT NOT NULL,
                "Deadline" TEXT NOT NULL,
                "TargetWordCount" INTEGER NOT NULL,
                "CurrentWordCount" INTEGER NOT NULL,
                "Priority" TEXT NOT NULL,
                "Status" TEXT NOT NULL
            );
            INSERT INTO "Assessments"
                ("Id", "Title", "ModuleName", "Deadline", "TargetWordCount", "CurrentWordCount", "Priority", "Status")
            VALUES (40, 'Legacy assessment', 'Legacy module', '2027-02-01', 900, 321, 'Medium', 'In progress');
            CREATE TABLE "StudyDocuments" (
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
            CREATE UNIQUE INDEX "IX_StudyDocuments_AssessmentId"
                ON "StudyDocuments" ("AssessmentId") WHERE "AssessmentId" IS NOT NULL;
            CREATE UNIQUE INDEX "IX_StudyDocuments_ClientId"
                ON "StudyDocuments" ("ClientId") WHERE "ClientId" IS NOT NULL;
            INSERT INTO "StudyDocuments"
                ("Id", "ClientId", "AssessmentId", "Title", "Content", "PlainText", "WordCount", "Revision",
                 "WritingSpeedWordsPerHour", "ProofreadingPercent", "AvailableHoursPerDay", "UpdatedAt")
            VALUES (80, 'legacy-document', 40, 'Legacy document', '<p>Preserved legacy draft</p>',
                'Preserved legacy draft', 3, 5, 300, 15, 2, '2026-11-29T10:00:00+00:00');
            """;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task AssertLegacyRecordsRemainUnownedAsync(string databasePath)
    {
        await using var connection = new SqliteConnection($"Data Source={databasePath}");
        await connection.OpenAsync();
        await using var assessmentCommand = connection.CreateCommand();
        assessmentCommand.CommandText =
            """SELECT "Title", "CurrentWordCount", "OwnerId" FROM "Assessments" WHERE "Id" = 40""";
        await using var assessment = await assessmentCommand.ExecuteReaderAsync();
        Assert.True(await assessment.ReadAsync());
        Assert.Equal("Legacy assessment", assessment.GetString(0));
        Assert.Equal(321, assessment.GetInt32(1));
        Assert.True(assessment.IsDBNull(2));
        await assessment.DisposeAsync();

        await using var documentCommand = connection.CreateCommand();
        documentCommand.CommandText =
            """SELECT "Title", "Content", "Revision", "OwnerId" FROM "StudyDocuments" WHERE "Id" = 80""";
        await using var document = await documentCommand.ExecuteReaderAsync();
        Assert.True(await document.ReadAsync());
        Assert.Equal("Legacy document", document.GetString(0));
        Assert.Equal("<p>Preserved legacy draft</p>", document.GetString(1));
        Assert.Equal(5, document.GetInt32(2));
        Assert.True(document.IsDBNull(3));
    }

    private sealed record GoogleChallenge(Uri CallbackUri, string State);

    private sealed class AntlerFactory : WebApplicationFactory<Program>
    {
        private static readonly string[] ConfigurationEnvironmentKeys =
        [
            "ConnectionStrings__Studyflow",
            "DataProtection__KeyPath",
            "Authentication__Google__ClientId",
            "Authentication__Google__ClientSecret"
        ];

        private readonly Dictionary<string, string?> previousEnvironmentValues;

        public AntlerFactory(
            string? testDirectory,
            bool configureGoogle = false,
            bool googleEmailVerified = true)
        {
            previousEnvironmentValues = ConfigurationEnvironmentKeys.ToDictionary(
                key => key, Environment.GetEnvironmentVariable);
            Environment.SetEnvironmentVariable(
                "ConnectionStrings__Studyflow",
                testDirectory is null ? null : $"Data Source={Path.Combine(testDirectory, "studyflow.db")}");
            Environment.SetEnvironmentVariable(
                "DataProtection__KeyPath",
                testDirectory is null ? null : Path.Combine(testDirectory, "keys"));
            Environment.SetEnvironmentVariable(
                "Authentication__Google__ClientId",
                configureGoogle ? "test-google-client" : null);
            Environment.SetEnvironmentVariable(
                "Authentication__Google__ClientSecret",
                configureGoogle ? "test-google-secret" : null);

            this.configureGoogle = configureGoogle;
            this.googleEmailVerified = googleEmailVerified;
        }

        private readonly bool configureGoogle;
        private readonly bool googleEmailVerified;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            if (configureGoogle)
            {
                builder.ConfigureTestServices(services =>
                    services.Configure<GoogleOptions>("Google", options =>
                    {
                        options.Backchannel = new HttpClient(
                            new FakeGoogleBackchannelHandler(googleEmailVerified));
                    }));
            }
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing) return;

            foreach (var (key, value) in previousEnvironmentValues)
                Environment.SetEnvironmentVariable(key, value);
        }
    }

    private sealed class FakeGoogleBackchannelHandler(bool emailVerified) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var requestUri = request.RequestUri!;
            if (requestUri.Host == "oauth2.googleapis.com" && requestUri.AbsolutePath == "/token")
            {
                var form = request.Content is null
                    ? ""
                    : await request.Content.ReadAsStringAsync(cancellationToken);
                if (!form.Contains("successful-test-code", StringComparison.Ordinal))
                    return JsonResponse(HttpStatusCode.BadRequest, """{"error":"invalid_grant"}""");

                return JsonResponse(HttpStatusCode.OK,
                    """{"access_token":"fake-access-token","expires_in":3600,"token_type":"Bearer"}""");
            }

            if (requestUri.Host == "www.googleapis.com"
                && requestUri.AbsolutePath == "/oauth2/v3/userinfo")
            {
                var verified = emailVerified ? "true" : "false";
                return JsonResponse(HttpStatusCode.OK,
                    $$"""{"sub":"google-student-001","email":"google.student@example.test","email_verified":{{verified}},"name":"Google Student"}""");
            }

            throw new InvalidOperationException("The fake Google backchannel received an unexpected endpoint.");
        }

        private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json) =>
            new(status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
    }

    private sealed class SharedCookieHandler(CookieContainer cookies, HttpMessageHandler innerHandler)
        : DelegatingHandler(innerHandler)
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var cookieHeader = cookies.GetCookieHeader(uri);
            if (!string.IsNullOrWhiteSpace(cookieHeader))
                request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);

            var response = await base.SendAsync(request, cancellationToken);
            if (response.Headers.TryGetValues("Set-Cookie", out var setCookies))
            {
                foreach (var cookie in setCookies)
                    cookies.SetCookies(uri, cookie);
            }
            return response;
        }
    }
}
