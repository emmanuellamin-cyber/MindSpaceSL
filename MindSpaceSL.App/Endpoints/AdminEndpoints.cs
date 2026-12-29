using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

internal static class AdminEndpoints
{
    public static void MapAdminEndpoints(this WebApplication app)
    {
        app.MapGet("/api/admin/safety-reports", async (AppDb database) =>
            await database.SafetyReports
                .OrderByDescending(report => report.CreatedUtc)
                .Select(report => new
                {
                    report.Id,
                    report.ReporterUserId,
                    report.ConversationId,
                    report.MessageId,
                    report.Category,
                    report.SharedContent,
                    report.Reason,
                    report.Status,
                    report.CreatedUtc,
                    report.ReviewedByUserId,
                    report.ReviewedUtc
                })
                .ToListAsync());

        app.MapPatch("/api/admin/safety-reports/{id:long}",
            async (long id, SafetyReportUpdate input, ClaimsPrincipal principal,
                UserManager<AppUser> users, AppDb database) =>
            {
                var report = await database.SafetyReports.FindAsync(id);
                if (report is null)
                    return Results.NotFound();
                if (input.Status is not ("Open" or "Reviewed" or "Referred" or "Resolved"))
                    return Results.BadRequest(new { error = "Choose Open, Reviewed, Referred or Resolved." });
                var reviewer = await users.GetUserAsync(principal);
                if (reviewer is null)
                    return Results.Unauthorized();
                report.Status = input.Status;
                report.ReviewedByUserId = reviewer.Id;
                report.ReviewedUtc = DateTime.UtcNow;
                await database.SaveChangesAsync();
                return Results.Ok(new { report.Id, report.Status, report.ReviewedUtc });
            });

        app.MapGet("/api/admin/professionals", async (AppDb database) =>
            await database.ProfessionalProfiles
                .OrderBy(profile => profile.CreatedUtc)
                .Select(profile => new
                {
                    profile.Id,
                    name = profile.User!.DisplayName,
                    email = profile.User.Email,
                    profile.ProfessionalTitle,
                    profile.Specialty,
                    profile.Qualifications,
                    profile.LicenseNumber,
                    profile.VerificationEvidenceReference,
                    profile.Location,
                    profile.Languages,
                    profile.Bio,
                    profile.VerificationStatus,
                    profile.VerificationReviewedByUserId,
                    profile.VerificationReviewedUtc,
                    profile.CreatedUtc
                })
                .ToListAsync());

        app.MapGet("/api/admin/professionals/{id:int}/reviews",
            async (int id, AppDb database, CancellationToken cancellationToken) =>
                await database.ProfessionalVerificationReviews.AsNoTracking()
                    .Where(review => review.ProfessionalProfileId == id)
                    .OrderByDescending(review => review.ReviewedUtc)
                    .Select(review => new
                    {
                        review.Id,
                        review.Status,
                        review.EvidenceReference,
                        review.ReviewerUserId,
                        review.ReviewedUtc
                    })
                    .ToListAsync(cancellationToken));

        app.MapPatch("/api/admin/professionals/{id:int}/verification",
            async (
                int id,
                VerificationIn input,
                ClaimsPrincipal principal,
                UserManager<AppUser> users,
                AppDb database,
                CancellationToken cancellationToken) =>
            {
                var profile = await database.ProfessionalProfiles.FindAsync([id], cancellationToken);
                if (profile is null)
                    return Results.NotFound();
                if (input.Status is not ("Approved" or "Rejected" or "Pending"))
                    return Results.BadRequest(new { error = "Choose Approved, Rejected or Pending." });
                if (input.EvidenceReference is not null &&
                    (string.IsNullOrWhiteSpace(input.EvidenceReference) ||
                     input.EvidenceReference.Trim().Length > 500))
                    return Results.BadRequest(new { error = "Provide a valid secure evidence reference." });
                var evidenceReference = input.EvidenceReference?.Trim()
                    ?? profile.VerificationEvidenceReference;
                if (input.Status == "Approved" && string.IsNullOrWhiteSpace(evidenceReference))
                    return Results.BadRequest(new { error = "An evidence reference is required before approving a specialist." });
                var reviewer = await users.GetUserAsync(principal);
                if (reviewer is null)
                    return Results.Unauthorized();

                profile.VerificationEvidenceReference = evidenceReference;
                profile.VerificationStatus = input.Status;
                profile.VerificationReviewedByUserId = reviewer.Id;
                profile.VerificationReviewedUtc = DateTime.UtcNow;
                database.ProfessionalVerificationReviews.Add(new ProfessionalVerificationReview
                {
                    ProfessionalProfileId = profile.Id,
                    ReviewerUserId = reviewer.Id,
                    Status = input.Status,
                    EvidenceReference = evidenceReference,
                    ReviewedUtc = profile.VerificationReviewedUtc.Value
                });
                await database.SaveChangesAsync(cancellationToken);
                return Results.Ok(new
                {
                    profile.Id,
                    profile.VerificationStatus,
                    profile.VerificationReviewedByUserId,
                    profile.VerificationReviewedUtc
                });
            });

        app.MapGet("/api/admin/reports", async (AppDb database) =>
            await database.Reports
                .OrderByDescending(report => report.Created)
                .Select(report => new
                {
                    report.Id,
                    report.CircleId,
                    report.PostId,
                    report.Nickname,
                    report.Reason,
                    report.Status,
                    report.Created,
                    postNickname = database.Posts
                        .Where(post => post.Id == report.PostId)
                        .Select(post => post.Nickname)
                        .FirstOrDefault(),
                    postContent = database.Posts
                        .Where(post => post.Id == report.PostId)
                        .Select(post => post.Body)
                        .FirstOrDefault()
                })
                .ToListAsync());

        app.MapPatch("/api/admin/reports/{id:int}",
            async (int id, ReportUpdate input, AppDb database) =>
            {
                var report = await database.Reports.FindAsync(id);
                if (report is null)
                    return Results.NotFound();
                if (input.Status is not ("Open" or "Reviewed" or "Resolved"))
                    return Results.BadRequest(new { error = "Choose Open, Reviewed or Resolved." });
                report.Status = input.Status;
                if (input.HidePostId.HasValue)
                {
                    var post = await database.Posts.FindAsync(input.HidePostId.Value);
                    if (post is null || post.CircleId != report.CircleId ||
                        (report.PostId.HasValue && report.PostId.Value != post.Id))
                        return Results.BadRequest(new
                        {
                            error = "The selected post does not belong to this report's circle."
                        });
                    post.Hidden = true;
                }

                await database.SaveChangesAsync();
                return Results.Ok(new
                {
                    report.Id,
                    report.CircleId,
                    report.Nickname,
                    report.Reason,
                    report.Status,
                    report.Created
                });
            });

        app.MapGet("/api/admin/insights", async (AppDb database) => new
        {
            checkIns = await database.Moods.CountAsync(),
            assessments = await database.Assessments.CountAsync(),
            members = await database.Members.CountAsync(member => member.Status == "Active"),
            waitlist = await database.Members.CountAsync(member => member.Status == "Waitlisted"),
            referrals = await database.Referrals.CountAsync(),
            openReports = await database.Reports.CountAsync(report => report.Status == "Open"),
            moods = await database.Moods
                .GroupBy(entry => entry.Mood)
                .Where(group => group.Count() >= 5)
                .Select(group => new { mood = group.Key, count = group.Count() })
                .ToListAsync(),
            circleCounts = await database.Circles
                .Select(circle => new
                {
                    name = circle.Name,
                    members = database.Members.Count(member =>
                        member.CircleId == circle.Id && member.Status == "Active")
                })
                .ToListAsync()
        });
    }
}
