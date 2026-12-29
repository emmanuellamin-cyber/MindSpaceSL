# MindSpace SL — Web prototype

MindSpace SL is a responsive web application backed by an ASP.NET Core 10 minimal API, PostgreSQL, Entity Framework Core and ASP.NET Core Identity. It is a local demonstration and development baseline, not a production service.

## Current functionality

- **MindSpace Care:** 1–5 mood check-ins with optional notes, a five-question informal reflection, coping resources and recent check-in history.
- **MindSpace Circles:** seeded and admin-managed peer circles, consent-based joining, capacity waitlists, member posts, reporting and moderation controls. Circle posts are not end-to-end encrypted.
- **MindSpace Professional:** specialist registration and admin review, specialist directory, consent-based referrals and specialist accept/decline workflows.
- **Private specialist chat:** a conversation becomes available after a specialist accepts a referral. New messages use an experimental browser-side E2EE implementation. The app also supports chat presence, privacy preferences and browser notification preferences.
- **Insights and administration:** aggregate activity, circle reports, safeguarding reports, circle management and specialist verification.

## Run locally on Windows

Prerequisites: the .NET 10 SDK and a PostgreSQL server. The PostgreSQL database and application user must exist and have the required permissions before first launch.

1. Open a terminal in `MindSpaceSL.App`.
2. Load the PostgreSQL settings into that terminal session; the script prompts for the database password and does not store it in the project:

   ```powershell
   Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
   . .\Set-MindSpace-Postgres-Environment.ps1
   ```

3. If an administrator account needs to be bootstrapped, load the admin settings in the same terminal session. Do not share that terminal or its credentials:

   ```powershell
   . .\Set-MindSpace-Admin-Environment.ps1
   ```

4. Restore and run:

   ```powershell
   dotnet restore
   dotnet run --urls http://localhost:5080
   ```

5. Open `http://localhost:5080`.

Development applies EF Core migrations at startup by default. The checked-in Staging and Production configurations disable automatic migrations; apply migrations as an explicit deployment step before starting the app. You can override this with `Database__ApplyMigrationsAtStartup`, but enabling startup migrations in a shared production environment is not recommended.

Outside Development, startup requires an explicit database connection string. Configure `MINDSPACE_DB` or the standard .NET `ConnectionStrings__MindSpace` setting through your local secret manager or deployment secret store. Do not put credentials in committed settings files. The repository's additive reconciliation migration has been applied to a restored test copy and the app passed a startup/health smoke test there; aggregate pre/post data counts and a detailed schema diff remain to be checked before using it against a valuable database.

The EF design-time factory used by `dotnet ef database update` reads `MINDSPACE_DB`; set it securely in the migration runner's environment when applying deployment migrations.

## Database migration preservation check

To compare the restored migration target with the original backup, restore a second copy of the backup into a new database named `mindspace_phase1_baseline`. Keep the already-migrated `mindspace_phase1_test` database. Then run the read-only comparison script from the app directory:

```powershell
Set-Location ".\MindSpaceSL.App"
.\Compare-MindSpace-TestDatabases.ps1
```

The script prompts for PostgreSQL credentials, compares aggregate row counts for the Identity and application tables, and reports column/index/constraint metadata differences. It does not modify either database.

Before a baseline schema or data update, create a custom-format PostgreSQL backup from the project directory:

```powershell
. .\Backup-MindSpace-Postgres.ps1
```

The script prompts for the database password, verifies a local connection, refuses to overwrite an existing output file and writes the backup to the Windows Desktop by default. An alternate filename can be supplied with `-OutputFile`. Do not commit the backup or paste its contents into source control or chat.

## API entry points

- `GET /api/health` is public.
- Most other API routes require a signed-in account; administrator and specialist routes have additional role checks.
- See the source-based [API inventory](./docs/API.md) and the versioned OpenAPI document at `/openapi/v1.json` in Development.
- Chat presence and settings requests are demonstrated in [chat-presence.http](./MindSpaceSL.App/chat-presence.http).
- The host and Identity setup are in [Program.cs](./MindSpaceSL.App/Program.cs). Care, Circle, specialist/referral, chat and administrator route groups are in the endpoint modules under `MindSpaceSL.App/Endpoints`; persistence models and contracts live in separate folders.

## Tests

Run the focused API integration tests from the repository root:

```powershell
dotnet test .\MindSpaceSL.sln
```

The twenty-eight API/configuration tests use isolated in-memory databases and run in GitHub Actions. The Phase 1 migration was also applied to an isolated PostgreSQL test copy and the app returned healthy at `/api/health`. A pristine backup restore and the migrated copy had matching aggregate counts across 23 tracked tables and no column/index/constraint metadata differences. This comparison does not verify row-by-row content. Phase 2 schema migrations are additive and must be applied through a controlled migration step; they have not been run against the user's existing database.

## Prototype limitations

- Web sign-in currently uses ASP.NET Identity cookies. Native Android authentication has not been implemented; the browser same-origin write protection also needs a deliberate mobile-auth design.
- Web chat presence is heartbeat-based. Browser notifications poll while the app is open; push delivery when it is closed is not configured.
- The private-chat encryption is experimental and has not had an independent cryptographic review. It does not provide production-grade key recovery or forward secrecy. Do not market it as equivalent to Signal or WhatsApp.
- Circle discussions are not end-to-end encrypted. The app does not provide trained 24/7 moderation, crisis monitoring, emergency dispatch or clinical care.
- Administrator approval is not independent verification of professional credentials.
- Do not use real sensitive health, crisis or chat data for demonstrations. Use fictional test data only.

## Recommended next milestones

1. Finish Phase 1 by verifying test-copy data/schema preservation, continuing focused service extraction, and documenting deploy-time migration/configuration procedures.
2. Stabilize and version the API contract and expand PostgreSQL-backed endpoint coverage.
3. Then begin Phase 2: complete the shared backend services and permission checks needed by web and Android.
4. Design native Android authentication and device-specific notification registration; add FCM only after the backend flow is tested.
5. Build the .NET MAUI client against the shared API.
6. Complete independent security, privacy, cryptographic and safeguarding reviews before any controlled pilot.
