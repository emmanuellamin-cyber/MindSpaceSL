# Phase 1 handoff

## Completed in this pass

- Established and pushed the baseline and Phase 1 updates through `6879850` to the owner's GitHub repository. The isolated database preservation comparison is complete.
- Added a root `.gitignore` for build output, databases, backups and local secrets.
- Replaced stale SQLite-oriented project README content with source-aligned PostgreSQL and Identity guidance; added a source-derived API inventory.
- Made startup database initialization provider-aware: relational providers apply EF migrations, while non-relational test providers use `EnsureCreated`.
- Added a password-safe PostgreSQL backup script that verifies connectivity and refuses to overwrite an existing backup.
- Added EF model configuration and an additive `ReconcileLegacySchema` migration for the legacy chat, specialist, presence/settings, and safety schema, plus the previously raw-SQL-created columns.
- Made the reconciliation migration idempotent for existing tables/columns/indexes and explicitly non-reversible to avoid dropping legacy data.
- Added a root `MindSpaceSL.sln` containing the web app and integration-test project, and extracted chat preference persistence into a focused service.
- Extracted shared chat-conversation participant lookup into a service used by chat message, key, presence, close and safeguarding routes.
- Extracted specialist referral response lifecycle into a service enforcing approved-profile, assigned-professional and pending-referral requirements.
- Moved the EF context, entities, request contracts and design-time factory out of `Program.cs` into `Data`, `Models` and `Contracts`.
- Moved Care, Circle, specialist/referral, chat/safeguarding and administrator route mappings into dedicated endpoint modules, leaving the root host responsible for application composition, Identity and middleware.
- Added isolated API/configuration tests for unauthenticated access, settings persistence/isolation, professional/admin role restrictions, chat participant isolation, referral-list isolation, referral lifecycle, presence privacy, metadata-only notification polling, Circles membership visibility and environment connection-string handling.
- Made explicit database configuration mandatory outside Development and disabled automatic migrations by default outside Development.
- Added checked-in Staging and Production migration-startup settings; Development retains its code default of applying migrations at startup. Added a GitHub Actions build/test workflow.
- Added a versioned OpenAPI v1 document available in Development and an integration test that checks its version and representative routes across API groups.
- Added a read-only PostgreSQL comparison script for aggregate table counts and column/index/constraint metadata between a pristine backup restore and the migrated test copy.
- Found the user-created Desktop backup `mindspace_sl_phase1_backup.backup` and successfully listed its custom-format archive and extracted schema-only/migration-history metadata without restoring it or reading application table contents.
- Verified application build, browser JavaScript syntax, backup and comparison script syntax, migration SQL generation, EF model/snapshot consistency, and nineteen automated tests.

## Backup schema findings

The verified archive's migration-history table contains only `20261216183810_InitialPostgresSchema` (`ProductVersion` `8.0.11`). The initial migration source creates the core Identity, care, Circles, professional demo, referral, report and resource tables. The backup schema also contains later tables and columns created by the application's raw startup DDL: `ProfessionalProfiles`, `ChatConversations`, `ChatMessages`, `UserEncryptionKeys`, `UserChatPresence`, `UserChatSettings`, `SafetyReports`, `Reports.PostId` and `Referrals.AssignedProfessionalUserId`.

This confirms schema evolution was split between EF migration history and startup SQL. The user restored the archive to the isolated `mindspace_phase1_test` database, applied the reconciliation migration successfully, and confirmed the app returned a healthy response when started against that copy. On 2026-12-29, the pristine `mindspace_phase1_baseline` restore was compared with the migrated test copy: aggregate row counts matched for all 23 tracked Identity/application tables, and no column, index or constraint metadata differences were reported. This is an aggregate/schema comparison, not a row-by-row content comparison.

The current EF reconciliation migration is generated from the updated model and is idempotent for the observed legacy schema. SQL generation and model/snapshot checks pass. It has been applied only to the isolated test copy, not to the existing local database. The existing local database remains untouched; any future deployment still requires its own verified backup and controlled migration plan.

In Development, migrations apply at startup by default. Other environments require an explicit connection string and do not apply migrations at startup unless `Database__ApplyMigrationsAtStartup` is explicitly enabled. Prefer a controlled deployment migration step.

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
- A copy was restored into the isolated `mindspace_phase1_test` database, and the reconciliation migration and app startup were tested there.
- Aggregate counts and schema metadata were compared on the isolated baseline and migrated copies; counts matched and no schema differences were reported.
- Generate and review a migration plan before it changes the live database.

## Test foundation

The nineteen automated tests use isolated EF InMemory databases; the separate restored PostgreSQL copy was used for the migration and app-startup smoke test. The tests do not replace a PostgreSQL-backed endpoint suite.

Recommended follow-up test coverage (not a blocker for the Phase 1 foundation):

- specialist referral decline and unverified-specialist behavior
- chat participant write/close/key authorization
- Circle report and moderation permissions

Run the current suite from the repository root:

```powershell
dotnet test .\MindSpaceSL.sln
```

The nineteen integration tests use an isolated in-memory database and fictional accounts. The test project must not use the default `mindspace_sl` database or any real user data.

## Phase 1 status

Phase 1 foundation and its defined preservation checks are complete. Phase 2 can begin. The Phase 1 work did not apply migrations to the existing local database.
