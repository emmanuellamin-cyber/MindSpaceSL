using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

internal static class CareEndpoints
{
    public static void MapCareEndpoints(this WebApplication app)
    {
        app.MapGet("/api/dashboard",
            async (ClaimsPrincipal principal, UserManager<AppUser> users, AppDb database) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                return Results.Ok(new
                {
                    moodCheckIns = await database.Moods.CountAsync(entry => entry.UserId == user.Id),
                    assessments = await database.Assessments.CountAsync(entry => entry.UserId == user.Id),
                    activeMembers = await database.Members.CountAsync(member =>
                        member.UserId == user.Id && member.Status == "Active"),
                    referrals = await database.Referrals.CountAsync(referral => referral.UserId == user.Id),
                    openReports = await database.Reports.CountAsync(report =>
                        report.UserId == user.Id && report.Status == "Open"),
                    circles = await database.Circles.CountAsync()
                });
            });

        app.MapGet("/api/moods",
            async (ClaimsPrincipal principal, UserManager<AppUser> users, AppDb database) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                return Results.Ok(await database.Moods
                    .Where(entry => entry.UserId == user.Id)
                    .OrderByDescending(entry => entry.Created)
                    .Take(100)
                    .Select(entry => new
                    {
                        entry.Id,
                        entry.Mood,
                        entry.Score,
                        entry.Note,
                        entry.Created
                    })
                    .ToListAsync());
            });

        app.MapPost("/api/moods",
            async (MoodIn input, ClaimsPrincipal principal, UserManager<AppUser> users, AppDb database) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                if (input.Score < 1 || input.Score > 5 || string.IsNullOrWhiteSpace(input.Mood) ||
                    input.Mood.Trim().Length > 40)
                    return Results.BadRequest(new { error = "Choose a valid mood and score from 1 to 5." });

                var mood = new MoodEntry
                {
                    UserId = user.Id,
                    Mood = input.Mood.Trim(),
                    Score = input.Score,
                    Note = InputText.Cut(input.Note, 1000),
                    Created = DateTime.UtcNow
                };
                database.Moods.Add(mood);
                await database.SaveChangesAsync();
                return Results.Ok(mood);
            });

        app.MapGet("/api/journals",
            async (ClaimsPrincipal principal, UserManager<AppUser> users,
                AppDb database, CancellationToken cancellationToken) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                return Results.Ok(await database.Journals.AsNoTracking()
                    .Where(entry => entry.UserId == user.Id)
                    .OrderByDescending(entry => entry.UpdatedUtc)
                    .Take(100)
                    .Select(entry => new
                    {
                        entry.Id,
                        entry.Title,
                        entry.Body,
                        entry.CreatedUtc,
                        entry.UpdatedUtc
                    })
                    .ToListAsync(cancellationToken));
            });

        app.MapPost("/api/journals",
            async (JournalIn input, ClaimsPrincipal principal, UserManager<AppUser> users,
                AppDb database, CancellationToken cancellationToken) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                if (!IsValidJournal(input))
                    return Results.BadRequest(new { error = "Provide a title up to 120 characters and an entry up to 20,000 characters." });

                var now = DateTimeOffset.UtcNow;
                var entry = new JournalEntry
                {
                    UserId = user.Id,
                    Title = input.Title.Trim(),
                    Body = input.Body.Trim(),
                    CreatedUtc = now,
                    UpdatedUtc = now
                };
                database.Journals.Add(entry);
                await database.SaveChangesAsync(cancellationToken);
                return Results.Created($"/api/journals/{entry.Id}", new
                {
                    entry.Id,
                    entry.Title,
                    entry.Body,
                    entry.CreatedUtc,
                    entry.UpdatedUtc
                });
            });

        app.MapGet("/api/journals/{id:int}",
            async (int id, ClaimsPrincipal principal, UserManager<AppUser> users,
                AppDb database, CancellationToken cancellationToken) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                var entry = await database.Journals.AsNoTracking()
                    .Where(candidate => candidate.Id == id && candidate.UserId == user.Id)
                    .Select(candidate => new
                    {
                        candidate.Id,
                        candidate.Title,
                        candidate.Body,
                        candidate.CreatedUtc,
                        candidate.UpdatedUtc
                    })
                    .FirstOrDefaultAsync(cancellationToken);
                return entry is null ? Results.NotFound() : Results.Ok(entry);
            });

        app.MapPut("/api/journals/{id:int}",
            async (int id, JournalIn input, ClaimsPrincipal principal,
                UserManager<AppUser> users, AppDb database, CancellationToken cancellationToken) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                if (!IsValidJournal(input))
                    return Results.BadRequest(new { error = "Provide a title up to 120 characters and an entry up to 20,000 characters." });
                var entry = await database.Journals.FirstOrDefaultAsync(
                    candidate => candidate.Id == id && candidate.UserId == user.Id,
                    cancellationToken);
                if (entry is null)
                    return Results.NotFound();

                entry.Title = input.Title.Trim();
                entry.Body = input.Body.Trim();
                entry.UpdatedUtc = DateTimeOffset.UtcNow;
                await database.SaveChangesAsync(cancellationToken);
                return Results.Ok(new
                {
                    entry.Id,
                    entry.Title,
                    entry.Body,
                    entry.CreatedUtc,
                    entry.UpdatedUtc
                });
            });

        app.MapDelete("/api/journals/{id:int}",
            async (int id, ClaimsPrincipal principal, UserManager<AppUser> users,
                AppDb database, CancellationToken cancellationToken) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                var entry = await database.Journals.FirstOrDefaultAsync(
                    candidate => candidate.Id == id && candidate.UserId == user.Id,
                    cancellationToken);
                if (entry is null)
                    return Results.NotFound();
                database.Journals.Remove(entry);
                await database.SaveChangesAsync(cancellationToken);
                return Results.NoContent();
            });

        app.MapGet("/api/resources", async (string? language, AppDb database) =>
        {
            var query = database.Resources.AsNoTracking().Where(resource => resource.IsPublished);
            if (!string.IsNullOrWhiteSpace(language))
                query = query.Where(resource => resource.Language == language);
            return await query.OrderBy(resource => resource.Category)
                .ThenBy(resource => resource.Title)
                .Select(resource => new
                {
                    resource.Id,
                    resource.Title,
                    resource.Category,
                    resource.Language,
                    resource.Body,
                    resource.Duration
                })
                .ToListAsync();
        });

        app.MapPost("/api/assessments",
            async (AssessmentIn input, ClaimsPrincipal principal,
                UserManager<AppUser> users, AppDb database) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                if (input.Answers is null || input.Answers.Length != 5 ||
                    input.Answers.Any(answer => answer < 0 || answer > 3))
                    return Results.BadRequest(new { error = "Answer all five questions." });

                var score = input.Answers.Sum();
                var assessment = new Assessment
                {
                    UserId = user.Id,
                    Score = score,
                    Created = DateTime.UtcNow,
                    Interpretation = score <= 4
                        ? "Lower reported distress"
                        : score <= 9
                            ? "Some reported distress"
                            : "Higher reported distress"
                };
                database.Assessments.Add(assessment);
                await database.SaveChangesAsync();
                return Results.Ok(new
                {
                    assessment.Id,
                    assessment.Score,
                    assessment.Interpretation,
                    notice = "This informal check-in is not a diagnosis, validated clinical assessment or safety test."
                });
            });
    }

    private static bool IsValidJournal(JournalIn input) =>
        !string.IsNullOrWhiteSpace(input.Title) &&
        input.Title.Trim().Length <= 120 &&
        !string.IsNullOrWhiteSpace(input.Body) &&
        input.Body.Trim().Length <= 20000;
}
