# Antler authentication and deployment notes

## Local development

The project targets .NET 10 LTS and uses ASP.NET Core Identity with EF Core 10 and SQLite. The first run creates the Identity schema through an EF migration and adds nullable `OwnerId` columns to the existing SQLite tables. Existing rows remain unowned and are excluded from user queries. No account is chosen automatically.

Run the app over HTTPS for realistic cookie and Google OAuth testing:

```sh
dotnet dev-certs https --trust
dotnet run --launch-profile https
```

The local data-protection key ring is written to `.keys/` so development sign-in survives app restarts. Do not copy this directory into source control or publish it.

The integration test host runs as `Testing` and fails startup unless `ConnectionStrings__Studyflow` points to a file in its unique temporary `antler-test-*` directory. Tests create and dispose only these temporary databases; they cannot fall back to `App_Data/studyflow.db`.

## Google OAuth setup

Google sign-in stays disabled unless both credentials are configured. Email/password registration and sign-in do not depend on Google.

1. Open [Google Cloud Console](https://console.cloud.google.com/) and select or create a project.
2. Configure the OAuth consent screen (branding, audience, and test users as appropriate). Complete Google’s verification process before allowing a public audience.
3. Create an OAuth client ID of type **Web application**.
4. Add this exact authorized redirect URI for the Desktop HTTPS launch profile: `https://localhost:7057/signin-google`. The callback path is `/signin-google`.
5. After Render has assigned a service hostname, add `https://<service-name>.onrender.com/signin-google` as an authorized redirect URI. Do not use a guessed hostname.
6. Store the values locally with .NET user-secrets (run from the project directory). The project already has a `UserSecretsId`; do not run `dotnet user-secrets init`:

   ```sh
   dotnet user-secrets set "Authentication:Google:ClientId" "<client-id>" --project WebApplication1.csproj
   dotnet user-secrets set "Authentication:Google:ClientSecret" "<client-secret>" --project WebApplication1.csproj
   ```

   Enter the credentials only in your local terminal; never paste the client secret into Copilot Chat or commit it. The application reads these values in Development and keeps Google sign-in disabled until both are present.
7. For Render, add `Authentication__Google__ClientId` and `Authentication__Google__ClientSecret` as private environment variables in the service dashboard. Never put credentials in `appsettings.json`, the Docker image, or Git.

Google sign-in requires a verified email from Google's user-info response (`email_verified` in the current v3 endpoint; `verified_email` is also accepted for compatibility). If that email already belongs to a local account, Antler refuses automatic matching; the user must sign in through the existing account. Account linking is not enabled in this version. Password-reset email is also not configured, so no reset link is shown.

## Docker build and local run

The multi-stage Dockerfile builds the Vite browser AI bundle with Node, publishes the .NET application, and uses the .NET 10 ASP.NET runtime image. The build context excludes SQLite databases, backups, user-secrets files, and local data-protection keys.

```sh
docker build -t antler-study .
docker run --rm -p 10000:10000 \
  -e PORT=10000 \
  -e ConnectionStrings__Studyflow="Data Source=/var/data/studyflow.db" \
  -e DataProtection__KeyPath=/var/data/keys \
  -v antler-study-data:/var/data \
  antler-study
```

Check `http://localhost:10000/healthz`; it returns only `{"status":"ok"}`. This application deliberately fails to start in Production when the SQLite path or data-protection key path is missing or relative. Both paths must point to persistent storage.

## Render setup (do not deploy until approved)

No Render service or paid resource has been created. Before creating a public service, use a separate deployment repository containing only the approved Desktop copy; the current local Git remote still names the university repository and must not be used for a deployment push.

When deployment is approved:

1. Create a Render **Web Service** using the Docker runtime and the separate deployment repository. The repository root should contain this Dockerfile.
2. Choose storage before selecting the Render plan. Render Free has ephemeral storage and is not suitable for this SQLite database or the local filesystem data-protection key ring. A persistent disk requires an eligible paid service; for Neon PostgreSQL, first migrate the application provider and schema (this code currently configures both EF contexts for SQLite and uses SQLite-specific startup SQL).
3. Configure the database and data-protection key storage on durable storage. For a paid SQLite deployment, mount a persistent disk at `/var/data` and set:
   - `ConnectionStrings__Studyflow=Data Source=/var/data/studyflow.db`
   - `DataProtection__KeyPath=/var/data/keys`
   - `ASPNETCORE_ENVIRONMENT=Production`
   - `PORT=10000` if the platform has not set it
4. Add the Google environment variables only after the OAuth client has been created and its final callback URI registered.
5. Configure `/healthz` as the service health-check path. Confirm the service uses HTTPS and durable storage is writable by the container user.
6. Verify the service and storage backups before inviting students. Never copy the local database or the pre-change backup into a public image or repository.

The forwarded-header middleware currently accepts one forwarded hop and clears the known-proxy allowlists; review and constrain trusted proxy handling before exposing the service publicly. Authentication cookies are HttpOnly, SameSite=Lax, and Secure outside Development. Production requires `DataProtection__KeyPath`; on Render Free, an ephemeral path would invalidate protected cookies and keys after restarts, so select a durable key store.

## Database options

| Topic | SQLite on a paid Render persistent disk | Render PostgreSQL |
|---|---|---|
| Cost and persistence | The disk is a paid add-on; size and current price depend on Render’s current plan/pricing. Data persists across deploys only while the disk remains attached. | Managed database pricing depends on the selected plan, storage, and backup/retention features. Confirm current price and recovery terms before choosing. |
| Migration effort | Lowest effort; keep the existing SQLite file and mount it at `/var/data`. Take a consistent backup before the first hosted startup. | Requires an approved provider/schema migration, data export/import, identity/data migration validation, and restore testing. No conversion is performed here. |
| Concurrency | SQLite supports concurrent readers but serializes writes; keep one app instance and expect limits under simultaneous autosaves. | Better fit for concurrent users and multiple app instances; supports independent database scaling. |
| Deployment reliability | Straightforward single-instance deployment, but availability and recovery depend on the paid disk and tested backups. Do not scale multiple writers against the same SQLite file. | Better managed-service operational model; availability, backups, and point-in-time recovery vary by plan and must be confirmed. |
| Existing data | The original local database remains SQLite. Legacy rows stay unowned unless explicitly assigned after review. | Legacy data still needs a controlled export/import and an explicit owner decision; PostgreSQL does not determine ownership for you. |

For initial development, retain SQLite. A Neon PostgreSQL deployment requires a separately approved provider and migration change, including replacing SQLite-specific setup code, adding PostgreSQL support for both Identity and study data, migrating the existing schema/data intentionally, and validating EF migrations. Do not point the current SQLite configuration at a Neon connection string.

### Explicit legacy ownership decision

The startup upgrade only adds nullable owner columns. All existing records remain `NULL` and invisible to every account, including the first registered user. No web endpoint claims them. To import them later, first stop the app, make and verify a fresh database backup, inspect the candidate account in `AspNetUsers`, and obtain an explicit decision about which account owns the legacy dataset. Only then run a reviewed transaction that fills `OwnerId` on `Assessments`, `AssessmentDrafts`, `StudyDocuments`, and `CalendarEvents` for those rows. Do not run a blanket update without confirming the account ID and intended record set.

## Privacy and release checklist

- Replace the current SQLite file with an intentional production database; never publish real student data as demo content.
- Agree a retention period and privacy contact. Account deletion and data export are not implemented; this is not a GDPR compliance claim.
- Test persistent-disk restore and authentication-cookie survival after a restart.
- Review logs and monitoring so document content, OAuth credentials, and passwords are never recorded.
- Run the integration tests with `dotnet test tests/Antler.IntegrationTests/Antler.IntegrationTests.csproj`.
