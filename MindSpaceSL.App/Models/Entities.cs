using Microsoft.AspNetCore.Identity;

internal sealed class AppUser : IdentityUser
{
    public string DisplayName { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
}

internal sealed class MoodEntry
{
    public int Id { get; set; }
    public string? UserId { get; set; }
    public string Mood { get; set; } = "";
    public int Score { get; set; }
    public string? Note { get; set; }
    public DateTime Created { get; set; }
}

internal sealed class JournalEntry
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
}

internal sealed class Resource
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string Category { get; set; } = "";
    public string Language { get; set; } = "";
    public string Body { get; set; } = "";
    public string Duration { get; set; } = "";
    public bool IsPublished { get; set; } = true;
    public DateTime? CreatedUtc { get; set; }
    public DateTime? UpdatedUtc { get; set; }
    public string? CreatedByUserId { get; set; }
    public string? UpdatedByUserId { get; set; }
}

internal sealed class Assessment
{
    public int Id { get; set; }
    public string? UserId { get; set; }
    public int Score { get; set; }
    public string Interpretation { get; set; } = "";
    public DateTime Created { get; set; }
}

internal sealed class Circle
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public string Description { get; set; } = "";
    public string Language { get; set; } = "";
    public int Capacity { get; set; }
    public bool IsOpen { get; set; } = true;
}

internal sealed class Member
{
    public int Id { get; set; }
    public string? UserId { get; set; }
    public int CircleId { get; set; }
    public string Nickname { get; set; } = "";
    public string Status { get; set; } = "";
    public DateTime Consented { get; set; }
}

internal sealed class CirclePost
{
    public int Id { get; set; }
    public string? UserId { get; set; }
    public int CircleId { get; set; }
    public string Nickname { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTime Created { get; set; }
    public bool Hidden { get; set; }
}

internal sealed class Professional
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";
    public string Specialty { get; set; } = "";
    public string Location { get; set; } = "";
    public string Languages { get; set; } = "";
    public string Verification { get; set; } = "";
}

internal sealed class Referral
{
    public int Id { get; set; }
    public string? UserId { get; set; }
    public int? ProfessionalId { get; set; }
    public string? AssignedProfessionalUserId { get; set; }
    public string? Name { get; set; }
    public string Contact { get; set; } = "";
    public string Reason { get; set; } = "";
    public bool Consent { get; set; }
    public string Status { get; set; } = "";
    public DateTime Created { get; set; }
}

internal sealed class ProfessionalProfile
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public AppUser? User { get; set; }
    public string ProfessionalTitle { get; set; } = "";
    public string Specialty { get; set; } = "";
    public string Qualifications { get; set; } = "";
    public string? LicenseNumber { get; set; }
    public string Location { get; set; } = "";
    public string Languages { get; set; } = "";
    public string Bio { get; set; } = "";
    public string? VerificationEvidenceReference { get; set; }
    public string VerificationStatus { get; set; } = "Pending";
    public string? VerificationReviewedByUserId { get; set; }
    public DateTime? VerificationReviewedUtc { get; set; }
    public bool Available { get; set; } = true;
    public string TimeZoneId { get; set; } = "UTC";
    public DateTime CreatedUtc { get; set; }
}

internal sealed class ProfessionalVerificationReview
{
    public int Id { get; set; }
    public int ProfessionalProfileId { get; set; }
    public string ReviewerUserId { get; set; } = "";
    public string Status { get; set; } = "";
    public string? EvidenceReference { get; set; }
    public DateTime ReviewedUtc { get; set; }
}

internal sealed class AppointmentSlot
{
    public int Id { get; set; }
    public int ProfessionalProfileId { get; set; }
    public DateTimeOffset StartsAtUtc { get; set; }
    public DateTimeOffset EndsAtUtc { get; set; }
    public bool IsBooked { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
}

internal sealed class Appointment
{
    public int Id { get; set; }
    public int SlotId { get; set; }
    public int ReferralId { get; set; }
    public string UserId { get; set; } = "";
    public string ProfessionalUserId { get; set; } = "";
    public string Status { get; set; } = "Scheduled";
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
    public string? CancelledByUserId { get; set; }
}

internal sealed class ChatConversation
{
    public int Id { get; set; }
    public int ReferralId { get; set; }
    public string UserId { get; set; } = "";
    public string ProfessionalUserId { get; set; } = "";
    public string Status { get; set; } = "Active";
    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
}

internal sealed class ChatMessage
{
    public long Id { get; set; }
    public int ConversationId { get; set; }
    public string SenderUserId { get; set; } = "";
    public string Body { get; set; } = "";
    public string? Iv { get; set; }
    public int EncryptionVersion { get; set; }
    public DateTime CreatedUtc { get; set; }
}

internal sealed class UserEncryptionKey
{
    public string UserId { get; set; } = "";
    public string PublicKey { get; set; } = "";
    public string Fingerprint { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
}

internal sealed class UserChatPresence
{
    public string UserId { get; set; } = "";
    public DateTimeOffset LastSeenUtc { get; set; }
}

internal sealed class UserChatSettings
{
    public string UserId { get; set; } = "";
    public bool ShowOnlineStatus { get; set; }
    public bool ShowLastSeen { get; set; }
    public bool NotificationsEnabled { get; set; }
}

internal sealed class SafetyReport
{
    public long Id { get; set; }
    public string ReporterUserId { get; set; } = "";
    public int ConversationId { get; set; }
    public long MessageId { get; set; }
    public string Category { get; set; } = "";
    public string SharedContent { get; set; } = "";
    public string Reason { get; set; } = "";
    public string Status { get; set; } = "Open";
    public DateTime CreatedUtc { get; set; }
    public string? ReviewedByUserId { get; set; }
    public DateTime? ReviewedUtc { get; set; }
}

internal sealed class Report
{
    public int Id { get; set; }
    public string? UserId { get; set; }
    public int CircleId { get; set; }
    public int? PostId { get; set; }
    public string Nickname { get; set; } = "";
    public string Reason { get; set; } = "";
    public string Status { get; set; } = "";
    public DateTime Created { get; set; }
}
