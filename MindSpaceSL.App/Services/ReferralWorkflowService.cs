using Microsoft.EntityFrameworkCore;

internal enum ReferralResponseOutcome
{
    Forbidden,
    NotFound,
    AlreadyActioned,
    Accepted,
    Declined
}

internal sealed class ReferralWorkflowService(AppDb database)
{
    public async Task<ReferralResponseOutcome> RespondAsync(
        int referralId,
        string professionalUserId,
        bool accept,
        CancellationToken cancellationToken)
    {
        var profile = await database.ProfessionalProfiles
            .FirstOrDefaultAsync(profile => profile.UserId == professionalUserId, cancellationToken);
        if (profile is null || profile.VerificationStatus != "Approved")
            return ReferralResponseOutcome.Forbidden;

        var referral = await database.Referrals.FirstOrDefaultAsync(
            candidate => candidate.Id == referralId &&
                candidate.AssignedProfessionalUserId == professionalUserId,
            cancellationToken);
        if (referral is null)
            return ReferralResponseOutcome.NotFound;

        if (referral.Status != "Pending")
            return ReferralResponseOutcome.AlreadyActioned;

        if (!accept)
        {
            referral.Status = "Declined";
            await database.SaveChangesAsync(cancellationToken);
            return ReferralResponseOutcome.Declined;
        }

        referral.Status = "Accepted";
        var now = DateTime.UtcNow;
        database.ChatConversations.Add(new ChatConversation
        {
            ReferralId = referral.Id,
            UserId = referral.UserId!,
            ProfessionalUserId = professionalUserId,
            Status = "Active",
            CreatedUtc = now,
            UpdatedUtc = now
        });
        await database.SaveChangesAsync(cancellationToken);
        return ReferralResponseOutcome.Accepted;
    }
}
