# Current API inventory

The versioned OpenAPI document is served at `/openapi/v1.json` in Development. This inventory describes the routes currently implemented in `MindSpaceSL.App/Endpoints/` and the authentication/health routes in `MindSpaceSL.App/Program.cs`. JSON request property names are case-insensitive in the current ASP.NET Core configuration.

The API currently runs in one ASP.NET Core application. Route handlers are being extracted into focused services, but this inventory is descriptive and is not a substitute for an OpenAPI contract.

## Authentication

The web app currently authenticates with an ASP.NET Identity cookie. Unless marked public below, routes require a signed-in account. Administrator and specialist routes also enforce roles in the backend.

| Method | Route | Access |
|---|---|---|
| POST | `/api/auth/register` | Public; creates and signs in a User |
| POST | `/api/auth/login` | Public; rate limited |
| POST | `/api/auth/logout` | Public |
| GET | `/api/auth/me` | Signed-in account |
| PATCH | `/api/auth/profile` | Signed-in account updates their own display name |
| GET | `/api/health` | Public |
| POST | `/api/professionals/register` | Public; rate limited; creates a pending Professional account |
| POST | `/api/mobile/auth/register` | Public; rate limited; registers Android account and issues bearer tokens |
| POST | `/api/mobile/auth/login` | Public; rate limited; issues Android bearer and refresh tokens |
| POST | `/api/mobile/auth/refresh` | Public; rate limited; rotates valid Android bearer and refresh tokens |

Android bearer authentication is available through the `/api/mobile/auth/*` routes. OIDC is not implemented; do not treat these framework-protected tokens as JWT/OIDC tokens.

Cookie-authenticated API writes require a same-origin `Origin` or `Referer` header. Android bearer requests are separate and do not use browser cookies. The current Android token path uses ASP.NET Core Identity's protected opaque tokens, not JWT/OIDC; access tokens expire after 15 minutes and refresh tokens after 14 days. Use HTTPS in all non-Development environments. Production deployments must persist and protect ASP.NET Core Data Protection keys and share the key ring across instances. Review token storage and device logout/revocation requirements before public production deployment.

## Care

| Method | Route | Purpose |
|---|---|---|
| GET | `/api/dashboard` | Signed-in user's dashboard summary |
| GET | `/api/moods` | Current user's check-ins |
| POST | `/api/moods` | Save `Mood`, `Score`, optional `Note` |
| GET | `/api/journals` | Current user's private journal entries |
| POST | `/api/journals` | Create an owner-only journal entry |
| GET | `/api/journals/{id}` | Read an owned entry; other users receive `404` |
| PUT | `/api/journals/{id}` | Update an owned entry |
| DELETE | `/api/journals/{id}` | Delete an owned entry |
| GET | `/api/resources?language={language}` | Read published coping resources, optionally filtered by language |
| GET | `/api/admin/resources` | Admin lists resources, drafts and audit metadata |
| POST | `/api/admin/resources` | Admin creates a draft and records author/time |
| PATCH | `/api/admin/resources/{id}` | Admin updates content or publication state and records editor/time |
| POST | `/api/assessments` | Submit `Answers` (five integer answers) |

## Circles

| Method | Route | Purpose |
|---|---|---|
| GET | `/api/circles` | List circles |
| GET | `/api/circles/{id}` | Read circle and permitted membership/posts view |
| POST | `/api/circles/{id}/join` | Join using `Nickname`, `AcceptedRules`, `AcceptedPrivacy` |
| POST | `/api/circles/{id}/leave` | Leave a circle |
| POST | `/api/circles/{id}/posts` | Post `Nickname` and `Body` as a member |
| POST | `/api/circles/{id}/report` | Report using optional `Nickname`, `Reason`, `PostId` |
| POST | `/api/admin/circles` | Admin creates a circle |
| PATCH | `/api/admin/circles/{id}` | Admin updates circle details/open state |
| GET | `/api/admin/reports` | Admin or Moderator reads circle reports |
| PATCH | `/api/admin/reports/{id}` | Admin or Moderator reviews/resolves a report; may hide its post |

## Specialists and referrals

| Method | Route | Purpose |
|---|---|---|
| GET | `/api/professionals` | List approved and available specialists |
| POST | `/api/referrals` | Submit a consented referral with `ProfessionalId`, `Name`, `Contact`, `Reason`, `Consent` |
| GET | `/api/my/referrals` | Current user's referrals and any created conversation IDs |
| GET | `/api/professional/profile` | Professional's own profile |
| PATCH | `/api/professional/availability` | Update `Available` |
| GET | `/api/professional/referrals` | Approved professional's assigned referrals |
| POST | `/api/professional/referrals/{id}/respond` | Accept/decline with `Accept`; accepting creates a conversation |
| PUT | `/api/professional/time-zone` | Set the approved specialist's IANA time-zone identifier |
| POST | `/api/professional/availability-slots` | Create a future UTC slot returned with the specialist's time zone |
| GET | `/api/professional/availability-slots` | List the specialist's slots |
| DELETE | `/api/professional/availability-slots/{id}` | Remove an unbooked slot without appointment history |
| GET | `/api/professionals/{id}/availability-slots` | Read open slots for an approved, available specialist |
| POST | `/api/appointments` | Book an open slot for the caller's accepted referral; conflicts return `409` |
| GET | `/api/my/appointments` | List the caller's appointments |
| GET | `/api/professional/appointments` | List appointments assigned to the approved specialist |
| POST | `/api/appointments/{id}/cancel` | Client cancels a scheduled appointment at least 24 hours ahead |
| PUT | `/api/appointments/{id}/reschedule` | Client moves a scheduled appointment at least 24 hours ahead |
| GET | `/api/admin/professionals` | Admin lists specialist applications |
| PATCH | `/api/admin/professionals/{id}/verification` | Admin updates `Status` to Approved, Rejected or Pending |
| GET | `/api/admin/professionals/{id}/reviews` | Admin reads the specialist's verification decision audit history |
| PATCH | `/api/professional/verification-evidence` | Pending specialist updates a secure evidence reference (not a file upload) |

## Chat and safeguarding

| Method | Route | Purpose |
|---|---|---|
| GET | `/api/chat/conversations` | List conversations for the signed-in participant |
| GET | `/api/chat/settings` | Read chat privacy/notification preferences |
| PUT | `/api/chat/settings` | Set `ShowOnlineStatus`, `ShowLastSeen`, `NotificationsEnabled` (online/last-seen hidden by default) |
| PUT | `/api/chat/presence` | Update the signed-in user's presence heartbeat |
| GET | `/api/chat/conversations/{id}/presence` | Read permitted peer presence |
| GET | `/api/chat/notifications?sinceUtc={timestamp}` | Poll metadata for new incoming messages; no message body is returned |
| GET | `/api/chat/conversations/{id}/keys` | Read participants' public encryption keys |
| PUT | `/api/chat/keys` | Register the account's public key and fingerprint |
| GET | `/api/chat/conversations/{id}/messages` | Read conversation messages as a participant |
| POST | `/api/chat/conversations/{id}/messages` | Send encrypted `Body`, `Iv`, `EncryptionVersion` |
| POST | `/api/chat/conversations/{id}/close` | Close a conversation as a participant |
| POST | `/api/safety/reports` | Explicitly submit `ConversationId`, `MessageId`, `Category`, `SharedContent`, `Reason`, `Consent` |
| GET | `/api/admin/safety-reports` | Admin reads user-submitted safeguarding cases |
| PATCH | `/api/admin/safety-reports/{id}` | Admin updates case `Status` |

## Android/API readiness notes

- The current browser same-origin middleware requires `Origin` or `Referer` on API writes. Native clients generally do not send these headers; add a separate bearer-authenticated path while retaining CSRF protection for cookie-authenticated web requests.
- The notification endpoint is for polling while a client is active. It does not send push notifications and does not register device tokens.
- Presence and chat settings are persisted in the shared PostgreSQL database. The current web UI uses heartbeat/polling; no SignalR hub is implemented.
- Chat payloads are subject to the experimental encryption limitations documented in `MindSpaceSL.App/MINDSPACE_CIRCLES_E2EE_SAFEGUARD_UPDATE.md`. This route inventory is not a security guarantee.
- Referral response is restricted to the assigned, approved professional and a pending referral. Acceptance creates the conversation; subsequent actions are rejected.
- Conversation message, key, presence, close and safeguarding routes check that the caller is a conversation participant.
- Circle nicknames are scoped to a circle and are the only identity exposed to peers; membership and post records retain the account link for authorized staff workflows.
- Journals are owner-only and user-deletable. No automatic expiry is configured.
- Specialist approval requires a secure evidence reference; each admin decision records reviewer, status, reference and time. Evidence files themselves are not uploaded or stored by these endpoints.
