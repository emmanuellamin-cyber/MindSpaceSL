# MindSpace SL — Circles, encrypted private chat and safeguarding update

## What this update adds

### MindSpace Circles
- Admins can create circles with name, category, description, languages and capacity.
- Admins can close a circle to new members and reopen it.
- Existing circle membership, nicknames, consent and discussions are retained.
- Circle reports now identify the reported post. Admins can review the report and hide the specific reported post.
- Circle screens explicitly disclose that circle posts are **not end-to-end encrypted** in this release and may be reviewed by authorised moderators after a report.

### Private specialist chat — E2EE beta
- Browser-side P-256 ECDH key agreement, HKDF-SHA-256 key derivation and AES-256-GCM message encryption.
- Private ECDH keys are generated as non-extractable Web Crypto keys and stored in browser IndexedDB. Private keys are never sent to the application API.
- The server stores ciphertext, a random per-message IV and an encryption-version marker. The chat message body column is widened to PostgreSQL `text`.
- The chat interface automatically registers keys, establishes encryption and pins the peer key on first contact (trust on first use). Users do not need to compare fingerprints or tick a verification box. If a previously pinned peer key changes, sending is paused and the user is asked to contact support.
- The server refuses new plaintext chat messages. Existing messages are retained as legacy plaintext and visibly labelled as not end-to-end encrypted.
- The server still enforces conversation-participant checks for key retrieval, message reads, writes and reports.

### User-controlled safeguarding disclosure
- A participant can choose a specific decrypted chat message and explicitly submit it to the safeguarding report queue.
- The selected message and the user's explanation are disclosed to administrators only after the user checks the consent box and submits the report.
- Admins can review and update the report status. Ordinary encrypted messages are not otherwise available through the admin endpoints.
- Safety information now states that the platform is not an emergency service and is not monitored 24/7. It directs people in immediate danger to urgent in-person help, the nearest hospital/health facility, local emergency services where available, and a trusted person.

## Important security limitations — do not describe this as production-ready

This is an **experimental E2EE implementation**, not an independently audited secure messaging product.

1. The protocol has not undergone independent cryptographic review or penetration testing.
2. It does not provide forward secrecy, multi-device synchronisation, secure key backup, account recovery or key rotation. Users must keep using the same browser profile and must not clear its site data. Losing browser data can permanently make encrypted messages unreadable.
3. Fingerprint verification is manual. Users must compare fingerprints outside this chat. A compromised application server could serve altered JavaScript; a browser-based web app cannot fully protect plaintext from a malicious client update delivered by the same server. A signed/independently verifiable client and security review are needed before making strong security promises.
4. This simplified onboarding uses trust on first use (TOFU). It removes the manual fingerprint ceremony, but it does not authenticate the first key exchange against an active server compromise. It is not equivalent to WhatsApp/Signal and must not be marketed as providing the same security guarantees.
5. **Circle discussions are not E2EE.** Circle posts remain readable by the application and can be reviewed by authorised moderators after a report. Group E2EE requires a separate audited group-key distribution and membership-change design.
6. The selected-message report feature intentionally copies the selected message into a separate safeguarding case after explicit consent. That case content is readable to authorised administrators.
7. The report queue does not provide real-time monitoring, automatic risk detection, 24/7 coverage or emergency dispatch. It must not be presented as a crisis service.
8. Admin approval in MindSpace is not proof of current professional registration. Credentials must be independently checked with the appropriate professional bodies.
9. This release does not supply a locally validated crisis hotline directory, clinical triage, or an approved Sierra Leone clinical escalation protocol.

Before public launch: commission an independent application and cryptographic security review; use HTTPS; harden and rotate secrets; implement audited key lifecycle and recovery; establish retention/deletion, backup and breach-response policies; appoint trained safeguarding staff with defined coverage and escalation duties; and have all clinical content, referral criteria, consent wording and emergency procedures reviewed by qualified Sierra Leonean professionals and relevant authorities.

## Safe installation

1. Stop the running app with `Ctrl+C`.
2. Back up the entire `MindSpaceSL.App` folder.
3. Back up PostgreSQL before updating. From PowerShell, use the installed PostgreSQL utility (the command prompts for the database password):

   ```powershell
   & "C:\Program Files\PostgreSQL\19\bin\pg_dump.exe" -U mindspace_app -h localhost -p 5432 -d mindspace_sl -F c -f "$env:USERPROFILE\Desktop\mindspace_sl_before_circles_e2ee.backup"
   ```

4. Extract this update over the existing project folder and allow the source files to be replaced. Do not delete `mindspace_sl`, `mindspace.db` or `mindspace-auth.db`.
5. In the project folder, load the PostgreSQL environment in the same PowerShell session:

   ```powershell
   Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
   . .\Set-MindSpace-Postgres-Environment.ps1
   ```

   Load the admin environment only if you need the existing bootstrap process; do not change the admin credentials just to apply this update.
6. Build and run:

   ```powershell
   dotnet restore
   dotnet build
   dotnet run --urls http://localhost:5080
   ```

7. Open `http://localhost:5080`. Hard-refresh with `Ctrl+Shift+R` if the browser has cached old JavaScript.

The app applies additive, idempotent SQL at startup for the new key and safeguarding tables and the extra columns. It does not drop existing user, referral, circle or message data. Keep the PostgreSQL backup until the updated app has been tested.

## Test plan

### A. Circles
1. Sign in as Admin → Insights & admin → MindSpace Circles management.
2. Create a test circle with a fictional description and capacity.
3. Sign in as a normal user in a separate browser profile, open MindSpace Circles, accept both consent checkboxes and join using a pseudonym.
4. Post a fictional test message. Report it.
5. Return as Admin, review the circle report and hide the reported post. Confirm it no longer appears in the circle.
6. Close and reopen the test circle from the admin panel.

### B. E2EE private chat
1. Use the same browser profile for each account every time; do not clear site data.
2. Sign in as the normal user and open the active specialist conversation. This creates/registers that browser's public key. If the other key is not ready, the UI asks the other participant to open the same chat.
3. Sign in as the specialist in a separate browser profile and open the same conversation to register their key.
4. Reopen the chat as each participant. Compare the two fingerprints over a separate trusted channel. Each person's own fingerprint must match the other person's displayed peer fingerprint. Only then check the verification box.
5. Send fictional test messages from both accounts. Confirm both can decrypt them.
6. Inspect PostgreSQL `ChatMessages.Body`: new message values should be base64 ciphertext, with `EncryptionVersion = 1` and a non-null IV. Do not paste ciphertext or real chat contents into support requests.
7. Report one test message with explicit consent. Confirm it appears under Admin → Safeguarding reports. Confirm no ordinary chat message content is shown in the admin queue unless a user submitted it.

Useful database checks:

```sql
SELECT "Id", "ConversationId", "SenderUserId", "EncryptionVersion",
       "Iv" IS NOT NULL AS "HasIv", length("Body") AS "StoredLength", "CreatedUtc"
FROM "ChatMessages" ORDER BY "Id" DESC LIMIT 10;

SELECT "UserId", "Fingerprint", "CreatedUtc" FROM "UserEncryptionKeys";

SELECT "Id", "Category", "Status", "CreatedUtc", "ReviewedByUserId", "ReviewedUtc"
FROM "SafetyReports" ORDER BY "Id" DESC;

SELECT "Id", "Name", "IsOpen", "Capacity" FROM "Circles" ORDER BY "Id";
```

Run `dotnet build` on the Windows development machine before using the update. The package was checked for JavaScript syntax and source consistency in the preparation environment, but that environment did not have the .NET SDK, so a C# build could not be run here.
