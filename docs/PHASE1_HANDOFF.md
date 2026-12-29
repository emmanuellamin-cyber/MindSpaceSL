# Phase 1 handoff

## Completed in this pass

- Established and pushed the initial Git baseline (`992b07b`) to the owner's GitHub repository. The current Phase 1 work described below is not yet committed.
- Added a root `.gitignore` for build output, databases, backups and local secrets.
- Replaced stale SQLite-oriented project README content with source-aligned PostgreSQL and Identity guidance; added a source-derived API inventory.
- Made startup database initialization provider-aware: relational providers apply EF migrations, while non-relational test providers use `EnsureCreated`.
- Added a password-safe PostgreSQL backup script that verifies connectivity and refuses to overwrite an existing backup.
- Added EF model configuration and an additive `ReconcileLegacySchema` migration for the legacy chat, specialist, presence/settings, and safety schema, plus the previously raw-SQL-created columns.
- Made the reconciliation migration idempotent for existing tables/columns/indexes and explicitly non-reversible to avoid dropping legacy data.
- Added a root `MindSpaceSL.sln` containing the web app and integration-test project, and extracted chat preference persistence into a focused service.
- Added an isolated integration-test project. Tests verify chat settings are protected by authentication, that a signed-in user can read defaults and persist changed preferences, and that preferences remain isolated between accounts.
- Found the user-created Desktop backup `mindspace_sl_phase1_backup.backup` and successfully listed its custom-format archive and extracted schema-only/migration-history metadata without restoring it or reading application table contents.
- Verified application build, browser JavaScript syntax, backup script syntax, migration SQL generation, EF model/snapshot consistency, and the focused integration tests.

## Backup schema findings

The verified archive's migration-history table contains only `20261216183810_InitialPostgresSchema` (`ProductVersion` `8.0.11`). The initial migration source creates the core Identity, care, Circles, professional demo, referral, report and resource tables. The backup schema also contains later tables and columns created by the application's raw startup DDL: `ProfessionalProfiles`, `ChatConversations`, `ChatMessages`, `UserEncryptionKeys`, `UserChatPresence`, `UserChatSettings`, `SafetyReports`, `Reports.PostId` and `Referrals.AssignedProfessionalUserId`.

This confirms schema evolution was split between EF migration history and startup SQL. The archive listing and schema extraction demonstrate that the backup is readable, but a restore into an isolated PostgreSQL database has not been performed; backup recovery is not yet fully verified.

The current EF reconciliation migration is generated from the updated model and is idempotent for the observed legacy schema. SQL generation and model/snapshot checks pass. It has **not** been applied to any database. Validate it by restoring a copy of the backup into an isolated PostgreSQL database and comparing before/after schema and data before considering a real deployment.

## Database baseline

Run the backup script in a PowerShell window:

```powershell
Set-Location "C:\Users\emman\Desktop\MY FYP\MindSpaceSL_Prototype\MindSpaceSL.App"
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
. .\Backup-MindSpace-Postgres.ps1
```

The user reports the backup exists at `C:\Users\emman\Desktop\mindspace_sl_phase1_backup.backup`. It was found locally and its archive structure is readable. The script prompts for the PostgreSQL password; it does not store or print the password.

After the backup succeeds, the live schema can be inspected read-only. Do not run migrations or startup updates against the live database until the backup is verified and the migration gap is reviewed.

## Schema review checklist

- Compare `AspNetUsers`, `AspNetRoles`, `AspNetRoleClaims`, `AspNetUserClaims`, `AspNetUserLogins`, `AspNetUserRoles`, `AspNetUserTokens` and application tables with the initial EF migration and live database.
- Identify every table/column/index introduced by startup SQL: `ProfessionalProfiles`, `ChatConversations`, `ChatMessages`, `UserEncryptionKeys`, `SafetyReports`, `UserChatPresence`, `UserChatSettings`, `AssignedProfessionalUserId`, and `Reports.PostId`.
- Determine whether the live migration history matches the migration assembly.
- Import a copy into an isolated PostgreSQL test database before creating reconciliation migrations.
- Verify existing data counts and representative records, not real sensitive data.
- Generate and review a migration plan before it changes the live database.

## Test foundation

The new test project uses an isolated EF InMemory database for the behaviors it covers; it does not validate PostgreSQL-specific migration behavior. Extend the suite with an isolated PostgreSQL integration target before production schema changes. The test plan should also cover:

- account registration and login
- default and privileged role authorization
- referral participant assignment and response
- chat participant read/write/close authorization
- chat settings and presence privacy
- circle membership/report permissions
- metadata-only notification polling

Run the current suite from the repository root:

```powershell
dotnet test .\MindSpaceSL.sln
```

The test project must not use the default `mindspace_sl` database or any real user data.

## Remaining Phase 1 work

- Restore the backup to an isolated PostgreSQL database and validate the reconciliation migration there; do not apply it to the existing local database until credentials, backup restoration, and migration effects are verified.
- Continue extracting API/business logic and persistence responsibilities from `Program.cs` in small tested steps.
- Add focused tests for authorization, referral lifecycle, presence privacy, circles and notifications.
- Document API contracts and separate development/staging/production configuration.
