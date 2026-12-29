using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

internal sealed class AppDb(DbContextOptions<AppDb> options) : IdentityDbContext<AppUser>(options)
{
    public DbSet<MoodEntry> Moods => Set<MoodEntry>();
    public DbSet<JournalEntry> Journals => Set<JournalEntry>();
    public DbSet<Resource> Resources => Set<Resource>();
    public DbSet<Assessment> Assessments => Set<Assessment>();
    public DbSet<Circle> Circles => Set<Circle>();
    public DbSet<Member> Members => Set<Member>();
    public DbSet<CirclePost> Posts => Set<CirclePost>();
    public DbSet<Professional> Professionals => Set<Professional>();
    public DbSet<Referral> Referrals => Set<Referral>();
    public DbSet<Report> Reports => Set<Report>();
    public DbSet<ProfessionalProfile> ProfessionalProfiles => Set<ProfessionalProfile>();
    public DbSet<ProfessionalVerificationReview> ProfessionalVerificationReviews => Set<ProfessionalVerificationReview>();
    public DbSet<AppointmentSlot> AppointmentSlots => Set<AppointmentSlot>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<ChatConversation> ChatConversations => Set<ChatConversation>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
    public DbSet<UserEncryptionKey> UserEncryptionKeys => Set<UserEncryptionKey>();
    public DbSet<UserChatPresence> UserChatPresence => Set<UserChatPresence>();
    public DbSet<UserChatSettings> UserChatSettings => Set<UserChatSettings>();
    public DbSet<SafetyReport> SafetyReports => Set<SafetyReport>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<Referral>().Property(x => x.AssignedProfessionalUserId);
        modelBuilder.Entity<ProfessionalProfile>().ToTable("ProfessionalProfiles");
        modelBuilder.Entity<ChatConversation>().ToTable("ChatConversations");
        modelBuilder.Entity<ChatMessage>().ToTable("ChatMessages");
        modelBuilder.Entity<UserEncryptionKey>().ToTable("UserEncryptionKeys").HasKey(x => x.UserId);
        modelBuilder.Entity<UserChatPresence>().ToTable("UserChatPresence").HasKey(x => x.UserId);
        modelBuilder.Entity<UserChatSettings>().ToTable("UserChatSettings").HasKey(x => x.UserId);
        modelBuilder.Entity<SafetyReport>().ToTable("SafetyReports");
        modelBuilder.Entity<Resource>().Property(resource => resource.IsPublished).HasDefaultValue(true);
        modelBuilder.Entity<JournalEntry>()
            .HasIndex(entry => new { entry.UserId, entry.UpdatedUtc });
        modelBuilder.Entity<JournalEntry>()
            .HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(entry => entry.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        var professionalProfiles = modelBuilder.Entity<ProfessionalProfile>();
        professionalProfiles.Property(x => x.ProfessionalTitle).HasMaxLength(100);
        professionalProfiles.Property(x => x.Specialty).HasMaxLength(160);
        professionalProfiles.Property(x => x.Qualifications).HasMaxLength(500);
        professionalProfiles.Property(x => x.LicenseNumber).HasMaxLength(120);
        professionalProfiles.Property(x => x.Location).HasMaxLength(120);
        professionalProfiles.Property(x => x.Languages).HasMaxLength(160);
        professionalProfiles.Property(x => x.Bio).HasMaxLength(1200);
        professionalProfiles.Property(x => x.VerificationStatus).HasMaxLength(30).HasDefaultValue("Pending");
        professionalProfiles.Property(x => x.Available).HasDefaultValue(true);
        professionalProfiles.Property(x => x.TimeZoneId).HasMaxLength(100).HasDefaultValue("UTC");
        professionalProfiles.HasIndex(x => x.UserId).IsUnique()
            .HasDatabaseName("ProfessionalProfiles_UserId_key");
        professionalProfiles.HasIndex(x => x.VerificationStatus);
        professionalProfiles.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("ProfessionalProfiles_UserId_fkey");

        var professionalReviews = modelBuilder.Entity<ProfessionalVerificationReview>();
        professionalReviews.ToTable("ProfessionalVerificationReviews");
        professionalReviews.Property(review => review.Status).HasMaxLength(30);
        professionalReviews.Property(review => review.EvidenceReference).HasMaxLength(500);
        professionalReviews.HasIndex(review => new { review.ProfessionalProfileId, review.ReviewedUtc });
        professionalReviews.HasOne<ProfessionalProfile>()
            .WithMany()
            .HasForeignKey(review => review.ProfessionalProfileId)
            .OnDelete(DeleteBehavior.Cascade);

        var appointmentSlots = modelBuilder.Entity<AppointmentSlot>();
        appointmentSlots.ToTable("AppointmentSlots");
        appointmentSlots.HasIndex(slot => new { slot.ProfessionalProfileId, slot.StartsAtUtc });
        appointmentSlots.HasOne<ProfessionalProfile>()
            .WithMany()
            .HasForeignKey(slot => slot.ProfessionalProfileId)
            .OnDelete(DeleteBehavior.Cascade);

        var appointments = modelBuilder.Entity<Appointment>();
        appointments.ToTable("Appointments");
        appointments.Property(appointment => appointment.Status).HasMaxLength(24);
        appointments.HasIndex(appointment => appointment.ReferralId)
            .IsUnique()
            .HasFilter("\"Status\" = 'Scheduled'")
            .HasDatabaseName("IX_Appointments_ReferralId_Scheduled");
        appointments.HasIndex(appointment => appointment.SlotId);
        appointments.HasOne<AppointmentSlot>()
            .WithMany()
            .HasForeignKey(appointment => appointment.SlotId)
            .OnDelete(DeleteBehavior.Restrict);
        appointments.HasOne<Referral>()
            .WithMany()
            .HasForeignKey(appointment => appointment.ReferralId)
            .OnDelete(DeleteBehavior.Cascade);
        appointments.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(appointment => appointment.UserId)
            .OnDelete(DeleteBehavior.Cascade);
        appointments.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(appointment => appointment.ProfessionalUserId)
            .OnDelete(DeleteBehavior.Cascade);

        var conversations = modelBuilder.Entity<ChatConversation>();
        conversations.Property(x => x.Status).HasMaxLength(24).HasDefaultValue("Active");
        conversations.HasIndex(x => x.ReferralId).IsUnique()
            .HasDatabaseName("ChatConversations_ReferralId_key");
        conversations.HasIndex(x => x.UserId);
        conversations.HasIndex(x => x.ProfessionalUserId);
        conversations.HasOne<Referral>().WithMany().HasForeignKey(x => x.ReferralId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("ChatConversations_ReferralId_fkey");
        conversations.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("ChatConversations_UserId_fkey");
        conversations.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ProfessionalUserId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("ChatConversations_ProfessionalUserId_fkey");

        var messages = modelBuilder.Entity<ChatMessage>();
        messages.Property(x => x.Body).HasColumnType("text");
        messages.Property(x => x.Iv).HasMaxLength(64);
        messages.Property(x => x.EncryptionVersion).HasDefaultValue(0);
        messages.HasIndex(x => new { x.ConversationId, x.Id })
            .HasDatabaseName("IX_ChatMessages_ConversationId_Id");
        messages.HasIndex(x => new { x.CreatedUtc, x.Id })
            .HasDatabaseName("IX_ChatMessages_CreatedUtc_Id");
        messages.HasOne<ChatConversation>().WithMany().HasForeignKey(x => x.ConversationId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("ChatMessages_ConversationId_fkey");
        messages.HasOne<AppUser>().WithMany().HasForeignKey(x => x.SenderUserId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("ChatMessages_SenderUserId_fkey");

        var encryptionKeys = modelBuilder.Entity<UserEncryptionKey>();
        encryptionKeys.Property(x => x.Fingerprint).HasMaxLength(128);
        encryptionKeys.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("UserEncryptionKeys_UserId_fkey");

        modelBuilder.Entity<UserChatPresence>().HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("UserChatPresence_UserId_fkey");
        modelBuilder.Entity<UserChatSettings>().HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("UserChatSettings_UserId_fkey");

        modelBuilder.Entity<UserChatSettings>(settings =>
        {
            settings.Property(x => x.ShowOnlineStatus).HasDefaultValue(false);
            settings.Property(x => x.ShowLastSeen).HasDefaultValue(false);
            settings.Property(x => x.NotificationsEnabled).HasDefaultValue(false);
        });

        var safetyReports = modelBuilder.Entity<SafetyReport>();
        safetyReports.Property(x => x.Category).HasMaxLength(80);
        safetyReports.Property(x => x.Reason).HasMaxLength(500);
        safetyReports.Property(x => x.Status).HasMaxLength(24).HasDefaultValue("Open");
        safetyReports.HasIndex(x => new { x.Status, x.CreatedUtc });
        safetyReports.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ReporterUserId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("SafetyReports_ReporterUserId_fkey");
        safetyReports.HasOne<ChatConversation>().WithMany().HasForeignKey(x => x.ConversationId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("SafetyReports_ConversationId_fkey");
        safetyReports.HasOne<ChatMessage>().WithMany().HasForeignKey(x => x.MessageId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("SafetyReports_MessageId_fkey");
    }
}
