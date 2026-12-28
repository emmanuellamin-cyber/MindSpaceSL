# Phase 1 handoff

## Completed in this pass

- Added a root `.gitignore` for build output, databases, backups and local secrets.
- Replaced stale SQLite-oriented project README content with source-aligned PostgreSQL and Identity guidance.
- Added a source-derived API inventory for shared web/Android planning.
- Made startup database initialization provider-aware so isolated non-relational test databases can run without PostgreSQL-only migration/DDL SQL.
- Added a password-safe PostgreSQL backup script that verifies connectivity and refuses to overwrite an existing backup.
- Verified the application build and browser JavaScript syntax after the Phase 1 startup change.
- Found the user-created Desktop backup `mindspace_sl_phase1_backup.backup` and successfully listed its custom-format archive and extracted schema-only/migration-history metadata without restoring it or reading application table contents.
- Initialized a local Git repository and verified generated build output and local database files are ignored. No commit was created.

## Backup schema findings

The verified archive's migration-history table contains only `20261216183810_InitialPostgresSchema` (`ProductVersion` `8.0.11`). The initial migration source creates the core Identity, care, Circles, professional demo, referral, report and resource tables. The backup schema also contains later tables and columns created by the application's raw startup DDL: `ProfessionalProfiles`, `ChatConversations`, `ChatMessages`, `UserEncryptionKeys`, `UserChatPresence`, `UserChatSettings`, `SafetyReports`, `Reports.PostId` and `Referrals.AssignedProfessionalUserId`.

This confirms schema evolution is split between EF migration history and startup SQL. The archive listing and schema extraction demonstrate that the backup is readable, but a restore into an isolated PostgreSQL database has not been performed; backup recovery is not yet fully verified.

An untracked `20261228145348_Phase1Reconciliation` migration and its designer appeared in the workspace during this work. The user confirmed they did not create it. It has not been changed, staged, run or committed. It overlaps the startup DDL, and its `Down` method drops chat/presence tables; do not apply or commit it until its origin and safety are reviewed. The model snapshot was also modified at the same time and must be reconciled with the migration before a source baseline commit.

## User prerequisite for source baseline

Git must be installed and available on `PATH`, or Git operations must be performed in a VS Code/repository environment that already provides Git.

Once Git is available, initialize the baseline from the workspace root:

```powershell
git init
git add .
git -c user.name="MindSpace SL" -c user.email="mindspace-local@example.invalid" commit -m "Establish MindSpace SL Phase 1 baseline"
git status
```

Do not use a placeholder identity for a real team commit. Configure a real repository and private remote only after confirming the remote belongs to the project owner.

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

## Test foundation next

Create a separate test project and add only packages actually approved for the repository. An integration-test target should use an isolated PostgreSQL database or a provider appropriate to the behavior under test. It should cover:

- account registration and login
- default and privileged role authorization
- referral participant assignment and response
- chat participant read/write/close authorization
- chat settings and presence privacy
- circle membership/report permissions
- metadata-only notification polling

The test project must not use the default `mindspace_sl` database or any real user data.
