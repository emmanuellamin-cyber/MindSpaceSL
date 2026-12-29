internal sealed record MoodIn(int Score, string Mood, string? Note);
internal sealed record JournalIn(string Title, string Body);
internal sealed record LeaveIn(string Nickname);
internal sealed record AssessmentIn(int[] Answers);
internal sealed record JoinIn(string Nickname, bool AcceptedRules, bool AcceptedPrivacy);
internal sealed record PostIn(string Nickname, string Body);
internal sealed record ReportIn(string? Nickname, string? Reason, int? PostId);
internal sealed record ReferralIn(
    int? ProfessionalId,
    string? Name,
    string Contact,
    string Reason,
    bool Consent);
internal sealed record ReportUpdate(string Status, int? HidePostId);

internal sealed record RegisterIn(string DisplayName, string Email, string Password);
internal sealed record LoginIn(string Email, string Password);
internal sealed record MobileRefreshIn(string RefreshToken);
internal sealed record ProfileUpdateIn(string? DisplayName);
internal sealed record ProfessionalRegisterIn(
    string DisplayName,
    string Email,
    string Password,
    string ProfessionalTitle,
    string Specialty,
    string Qualifications,
    string? LicenseNumber,
    string Location,
    string Languages,
    string Bio,
    string? VerificationEvidenceReference = null);
internal sealed record EvidenceReferenceIn(string? EvidenceReference);
internal sealed record TimeZoneIn(string TimeZoneId);
internal sealed record AppointmentSlotIn(DateTimeOffset StartsAtUtc, DateTimeOffset EndsAtUtc);
internal sealed record BookAppointmentIn(int ReferralId, int SlotId);
internal sealed record RescheduleAppointmentIn(int SlotId);
internal sealed record AvailabilityIn(bool Available);
internal sealed record ReferralResponseIn(bool Accept);
internal sealed record ChatMessageIn(string Body, string Iv, int EncryptionVersion);
internal sealed record ChatPublicKeyIn(string PublicKey, string Fingerprint);
internal sealed record ChatSettingsIn(bool ShowOnlineStatus, bool ShowLastSeen, bool NotificationsEnabled);
internal sealed record CircleCreateIn(string Name, string Category, string Description, string Language, int Capacity);
internal sealed record CircleManageIn(string? Name, string? Description, bool? IsOpen);
internal sealed record ResourceCreateIn(string Title, string Category, string Language, string Body, string Duration);
internal sealed record ResourceUpdateIn(
    string? Title,
    string? Category,
    string? Language,
    string? Body,
    string? Duration,
    bool? IsPublished);
internal sealed record SafetyReportIn(
    int ConversationId,
    long MessageId,
    string Category,
    string SharedContent,
    string Reason,
    bool Consent);
internal sealed record SafetyReportUpdate(string Status);
internal sealed record VerificationIn(string Status, string? EvidenceReference = null);
