using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

internal static class CircleEndpoints
{
    public static void MapCircleEndpoints(this WebApplication app)
    {
        app.MapGet("/api/circles", async (AppDb database) =>
            await database.Circles.ToListAsync());

        app.MapGet("/api/circles/{id:int}",
            async (int id, ClaimsPrincipal principal, UserManager<AppUser> users, AppDb database) =>
            {
                var circle = await database.Circles.FindAsync(id);
                if (circle is null)
                    return Results.NotFound();

                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();

                var membership = await database.Members.FirstOrDefaultAsync(member =>
                    member.CircleId == id && member.UserId == user.Id && member.Status == "Active");
                var posts = membership is null
                    ? new List<CirclePost>()
                    : await database.Posts
                        .Where(post => post.CircleId == id && !post.Hidden && post.UserId != null)
                        .OrderByDescending(post => post.Created)
                        .Take(100)
                        .ToListAsync();
                var safePosts = posts.Select(post =>
                    new { post.Id, nickname = post.Nickname, body = post.Body, created = post.Created });
                var members = await database.Members.CountAsync(member =>
                    member.CircleId == id && member.Status == "Active");
                return Results.Ok(new
                {
                    circle,
                    posts = safePosts,
                    members,
                    isMember = membership is not null,
                    nickname = membership?.Nickname
                });
            });

        app.MapPost("/api/circles/{id:int}/join",
            async (int id, JoinIn input, ClaimsPrincipal principal,
                UserManager<AppUser> users, AppDb database) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                var circle = await database.Circles.FindAsync(id);
                if (circle is null || !circle.IsOpen)
                    return Results.NotFound();
                if (!input.AcceptedRules || !input.AcceptedPrivacy)
                    return Results.BadRequest(new { error = "Review and accept the group rules and privacy limits first." });
                if (string.IsNullOrWhiteSpace(input.Nickname) || input.Nickname.Trim().Length > 30)
                    return Results.BadRequest(new { error = "Choose a nickname up to 30 characters." });

                var nickname = input.Nickname.Trim();
                var existing = await database.Members.FirstOrDefaultAsync(member =>
                    member.CircleId == id && member.UserId == user.Id);
                if (existing is not null && existing.Status != "Left")
                    return Results.Conflict(new { error = "You already have an active membership or are on the waitlist." });
                if (await database.Members.AnyAsync(member =>
                        member.CircleId == id && member.Nickname == nickname &&
                        member.UserId != user.Id && member.Status != "Left"))
                    return Results.Conflict(new { error = "Nickname already used in this circle." });

                var count = await database.Members.CountAsync(member =>
                    member.CircleId == id && member.Status == "Active");
                var member = existing ?? new Member();
                member.UserId = user.Id;
                member.CircleId = id;
                member.Nickname = nickname;
                member.Status = count >= circle.Capacity ? "Waitlisted" : "Active";
                member.Consented = DateTime.UtcNow;
                if (existing is null)
                    database.Members.Add(member);
                await database.SaveChangesAsync();
                return Results.Ok(new
                {
                    member.Id,
                    member.CircleId,
                    member.Nickname,
                    member.Status,
                    member.Consented
                });
            });

        app.MapPost("/api/circles/{id:int}/leave",
            async (int id, ClaimsPrincipal principal, UserManager<AppUser> users, AppDb database) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                var member = await database.Members.FirstOrDefaultAsync(candidate =>
                    candidate.CircleId == id && candidate.UserId == user.Id && candidate.Status != "Left");
                if (member is null)
                    return Results.NotFound();
                member.Status = "Left";
                await database.SaveChangesAsync();
                return Results.Ok(new { message = "Membership ended." });
            });

        app.MapPost("/api/circles/{id:int}/posts",
            async (int id, PostIn input, ClaimsPrincipal principal,
                UserManager<AppUser> users, AppDb database) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                var member = await database.Members.FirstOrDefaultAsync(candidate =>
                    candidate.CircleId == id && candidate.UserId == user.Id && candidate.Status == "Active");
                if (member is null)
                    return Results.Forbid();
                if (string.IsNullOrWhiteSpace(input.Body) || input.Body.Trim().Length > 1500)
                    return Results.BadRequest(new { error = "Message must be 1–1,500 characters." });

                var post = new CirclePost
                {
                    UserId = user.Id,
                    CircleId = id,
                    Nickname = member.Nickname,
                    Body = input.Body.Trim(),
                    Created = DateTime.UtcNow
                };
                database.Posts.Add(post);
                await database.SaveChangesAsync();
                return Results.Ok(new
                {
                    post.Id,
                    post.CircleId,
                    nickname = post.Nickname,
                    post.Body,
                    post.Created
                });
            });

        app.MapPost("/api/circles/{id:int}/report",
            async (int id, ReportIn input, ClaimsPrincipal principal,
                UserManager<AppUser> users, AppDb database) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                if (!await database.Circles.AnyAsync(circle => circle.Id == id))
                    return Results.NotFound();
                if (string.IsNullOrWhiteSpace(input.Reason) || input.Reason.Trim().Length > 500)
                    return Results.BadRequest(new { error = "Please provide a brief reason (up to 500 characters)." });
                if (input.PostId.HasValue && !await database.Posts.AnyAsync(post =>
                        post.Id == input.PostId.Value && post.CircleId == id))
                    return Results.BadRequest(new { error = "The selected post does not belong to this circle." });

                var membership = await database.Members.FirstOrDefaultAsync(member =>
                    member.CircleId == id && member.UserId == user.Id);
                var report = new Report
                {
                    UserId = user.Id,
                    CircleId = id,
                    PostId = input.PostId,
                    Nickname = membership?.Nickname ?? "Member",
                    Reason = input.Reason.Trim(),
                    Created = DateTime.UtcNow,
                    Status = "Open"
                };
                database.Reports.Add(report);
                await database.SaveChangesAsync();
                return Results.Ok(new
                {
                    report.Id,
                    message = "Report submitted. The current prototype does not provide live moderation or emergency response."
                });
            });

        app.MapPost("/api/admin/circles", async (CircleCreateIn input, AppDb database) =>
        {
            if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 100 ||
                string.IsNullOrWhiteSpace(input.Category) || input.Category.Trim().Length > 80 ||
                string.IsNullOrWhiteSpace(input.Description) || input.Description.Trim().Length > 600 ||
                string.IsNullOrWhiteSpace(input.Language) || input.Language.Trim().Length > 80 ||
                input.Capacity is < 3 or > 100)
                return Results.BadRequest(new { error = "Provide a name, category, description, language and a capacity between 3 and 100." });

            var circle = new Circle
            {
                Name = input.Name.Trim(),
                Category = input.Category.Trim(),
                Description = input.Description.Trim(),
                Language = input.Language.Trim(),
                Capacity = input.Capacity,
                IsOpen = true
            };
            database.Circles.Add(circle);
            await database.SaveChangesAsync();
            return Results.Ok(new { circle.Id, circle.Name, circle.IsOpen });
        });

        app.MapPatch("/api/admin/circles/{id:int}",
            async (int id, CircleManageIn input, AppDb database) =>
            {
                var circle = await database.Circles.FindAsync(id);
                if (circle is null)
                    return Results.NotFound();
                if (input.Name is not null)
                {
                    if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 100)
                        return Results.BadRequest(new { error = "Circle name is invalid." });
                    circle.Name = input.Name.Trim();
                }
                if (input.Description is not null)
                {
                    if (string.IsNullOrWhiteSpace(input.Description) || input.Description.Trim().Length > 600)
                        return Results.BadRequest(new { error = "Circle description is invalid." });
                    circle.Description = input.Description.Trim();
                }
                if (input.IsOpen.HasValue)
                    circle.IsOpen = input.IsOpen.Value;
                await database.SaveChangesAsync();
                return Results.Ok(new { circle.Id, circle.Name, circle.IsOpen });
            });
    }
}
