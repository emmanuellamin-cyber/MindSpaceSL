# MindSpace SL – Professional Portal and Private Referral Chat

This update adds professional account registration, administrator verification, referral assignment, and private one-to-one messaging to the existing .NET 10 / PostgreSQL application.

## What is included

- A separate specialist registration flow and `Professional` Identity role.
- Professional profile fields: title, expertise, qualifications, optional licence/registration number, location, languages and biography.
- New applications start as **Pending**. They do not appear in the public specialist directory or receive referrals until an administrator approves them.
- Administrator review and approve/reject actions in **Insights & admin → Specialist verification**.
- A directory containing approved and available specialists only.
- A simple keyword-based expertise match when a user selects **Find a suitable specialist**. Users may also choose a specific verified specialist. This is a preliminary routing aid, not clinical triage or diagnosis.
- Referral acceptance/decline in the specialist portal.
- A private conversation created only after a specialist accepts a referral.
- Message history, 15-second browser polling, and the ability for either participant to close a conversation.
- Server-side participant checks on every chat read/write; a user cannot access another person's conversation by changing its ID.
- Additive PostgreSQL table creation at startup. Existing accounts and records are not dropped or reset.

## Chat presence and notification preferences

- The signed-in web app sends a presence heartbeat every 20 seconds while its tab is visible. Presence expires after 60 seconds without a heartbeat; the other participant sees **Online**, **Last seen**, or **Status hidden** according to the user's privacy settings. Closing a tab may take up to 60 seconds to appear offline.
- Chat settings are account-backed: users can separately control online status, last-seen visibility and whether chat notifications are enabled.
- While the web app is open, it checks for incoming messages every 15 seconds. Browser notifications require browser permission and contain generic text only; push delivery after the web app is closed is not configured.
- Presence and settings are exposed through `/api/chat/presence`, `/api/chat/conversations/{id}/presence`, `/api/chat/settings` and `/api/chat/notifications`. The persisted state is in `UserChatPresence` and `UserChatSettings`, so a future Android client can use the same preferences and presence APIs. Native authentication and push delivery still need to be integrated for Android.

## Apply the update

1. Stop the currently running app with `Ctrl+C`.
2. Make a backup copy of your current project folder.
3. Extract this update ZIP into your existing `MindSpaceSL.App` project folder and allow source files to be replaced. Do not delete your PostgreSQL database or the SQLite backup files.
4. Open PowerShell in the project folder and load the existing database environment script:

   ```powershell
   Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
   . .\Set-MindSpace-Postgres-Environment.ps1
   ```

5. If you do not already have an administrator account, run the bootstrap script once in the same PowerShell window:

   ```powershell
   . .\Set-MindSpace-Admin-Environment.ps1
   ```

   Enter the admin email and a strong password locally. Do not send the password to anyone. The app creates/assigns the Admin role at startup. Keep this PowerShell window open while running the app. The environment values are for this process/session; they are not permanently saved in Windows.

6. Build and run:

   ```powershell
   dotnet restore
   dotnet build
   dotnet run --urls http://localhost:5080
   ```

7. Sign in with the administrator account. Open **Insights & admin → Specialist verification** to review applications.

## Test workflow

1. Open a private/incognito browser window or sign out.
2. Select **Specialist registration** on the sign-in screen.
3. Create a test specialist account using test details. The password must meet the app's Identity password policy.
4. Sign out and sign in as the administrator. Approve the test specialist in Specialist verification.
5. Sign out and sign in as the specialist. Open **Professional portal** and check availability.
6. Sign out and sign in as a normal user. Open **Professional support**, submit a referral, and give consent.
7. Sign in as the specialist, accept the referral and open the private conversation.
8. Sign back in as the user and open the conversation. Send messages from both accounts.
9. Verify persistence in PostgreSQL:

   ```sql
   SELECT "Id", "UserId", "ProfessionalTitle", "Specialty", "VerificationStatus", "Available"
   FROM "ProfessionalProfiles" ORDER BY "Id" DESC;

   SELECT "Id", "UserId", "AssignedProfessionalUserId", "Status", "Created"
   FROM "Referrals" ORDER BY "Id" DESC LIMIT 10;

   SELECT "Id", "ReferralId", "UserId", "ProfessionalUserId", "Status"
   FROM "ChatConversations" ORDER BY "Id" DESC;

   SELECT "Id", "ConversationId", "SenderUserId", "CreatedUtc"
   FROM "ChatMessages" ORDER BY "Id" DESC LIMIT 20;
   ```

Use fictional test data only while validating this prototype. Do not paste real people's mental-health disclosures or chat contents into support requests.

## Important limitations before real-world launch

This is an implementation milestone, not a declaration that the service is production-ready for clinical use. The keyword matching is only a basic directory-routing aid and must never decide urgency, diagnose, or replace professional judgement. A human administrator must independently verify professional identity, qualifications and current registration with the relevant bodies before approval.

Before onboarding real clients, complete an independent security and privacy review, deploy only over HTTPS, configure and protect ASP.NET Core Data Protection keys, establish encryption-at-rest and backup controls, define retention/deletion and incident-response procedures, add audit logging and abuse/reporting workflows, and have the consent, safeguarding, emergency escalation and clinical operating procedures reviewed by qualified Sierra Leonean professionals. The chat is not monitored for emergencies and is not an emergency response channel.

## Database note

The startup code creates `ProfessionalProfiles`, `ChatConversations`, and `ChatMessages` if they do not exist and adds `AssignedProfessionalUserId` to `Referrals` if absent. It does not delete existing tables or user records. Keep normal PostgreSQL backups before updating any application.
