# Phase 2 backend policy decisions

These are the user-approved defaults for shared-backend implementation. They apply to the API and data layer, not Phase 3 browser UI.

## Client authentication

- Preserve the existing ASP.NET Identity cookie flow for the web client.
- Add a separate bearer-token path for Android. Do not weaken same-origin protection for browser cookie writes.
- Both client paths must use the same account, role and resource authorization rules.
- The initial Android implementation uses ASP.NET Core Identity protected opaque bearer tokens (15-minute access, 14-day refresh), not JWT/OIDC. Review lifecycle/revocation and secure Android storage before public production deployment; HTTPS remains mandatory outside Development. Production deployments must also persist and protect ASP.NET Core Data Protection keys, sharing the key ring across instances when load-balanced, or issued tokens may become unreadable after restart or on another instance.

## Identity and care data

- Circle pseudonyms are peer-facing only; authorized staff workflows retain the real account link.
- Journals are owner-only, user-deletable and have no automatic expiry. Staff do not get general journal access.
- Specialist verification is a manual review by authorized administrators. A profile is not shown as verified until an approval decision is recorded and audited.
- Do not store credential-document contents in ordinary application tables. Use an access-controlled evidence reference unless a separately reviewed secure document-storage and retention design is approved.

## Referrals, appointments and presence

- Specialists publish slots in their IANA time zone; booking data must preserve the corresponding UTC instant and display zone.
- Clients may cancel or reschedule until 24 hours before the appointment. Enforce booking conflicts transactionally.
- Online and last-seen visibility are hidden by default. Users may opt in through separate preferences; peer presence responses must respect both participants' privacy settings.

## Safeguarding and notifications

- Safeguarding records are restricted to authorized safeguarding administrators. Audit every read and change.
- The service is not an emergency-monitoring or dispatch service.
- Preserve in-app notification behavior and preferences; add Android FCM delivery and per-device token registration without logging token values.
- FCM end-to-end delivery requires project setup and service credentials in the approved secret store. Never commit or paste credential values.

## Messaging encryption gate

The Signal feasibility evaluation is in [PHASE2_SIGNAL_EVALUATION.md](./PHASE2_SIGNAL_EVALUATION.md). No production-ready browser-and-Android Signal implementation has been approved; do not introduce a custom cryptographic port or make production-security claims until a supported browser implementation, interoperability evidence and independent review are available.
