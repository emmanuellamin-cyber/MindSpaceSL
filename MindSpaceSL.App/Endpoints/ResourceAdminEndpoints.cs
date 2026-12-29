using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

internal static class ResourceAdminEndpoints
{
    public static void MapResourceAdminEndpoints(this WebApplication app)
    {
        app.MapGet("/api/admin/resources", async (AppDb database, CancellationToken cancellationToken) =>
            await database.Resources.AsNoTracking()
                .OrderByDescending(resource => resource.UpdatedUtc ?? resource.CreatedUtc)
                .ThenBy(resource => resource.Title)
                .Select(resource => new
                {
                    resource.Id,
                    resource.Title,
                    resource.Category,
                    resource.Language,
                    resource.Body,
                    resource.Duration,
                    resource.IsPublished,
                    resource.CreatedUtc,
                    resource.CreatedByUserId,
                    resource.UpdatedUtc,
                    resource.UpdatedByUserId
                })
                .ToListAsync(cancellationToken));

        app.MapPost("/api/admin/resources",
            async (
                ResourceCreateIn input,
                ClaimsPrincipal principal,
                UserManager<AppUser> users,
                AppDb database,
                CancellationToken cancellationToken) =>
            {
                if (!IsValid(input.Title, input.Category, input.Language, input.Body, input.Duration))
                {
                    return Results.BadRequest(new { error = "Resource fields are required and must be within supported length limits." });
                }

                var editor = await users.GetUserAsync(principal);
                if (editor is null)
                    return Results.Unauthorized();

                var resource = new Resource
                {
                    Title = input.Title.Trim(),
                    Category = input.Category.Trim(),
                    Language = input.Language.Trim(),
                    Body = input.Body.Trim(),
                    Duration = input.Duration.Trim(),
                    IsPublished = false,
                    CreatedUtc = DateTime.UtcNow,
                    CreatedByUserId = editor.Id
                };
                database.Resources.Add(resource);
                await database.SaveChangesAsync(cancellationToken);

                return Results.Created("/api/admin/resources", new
                {
                    resource.Id,
                    resource.Title,
                    resource.Category,
                    resource.Language,
                    resource.Body,
                    resource.Duration,
                    resource.IsPublished,
                    resource.CreatedUtc,
                    resource.CreatedByUserId
                });
            });

        app.MapPatch("/api/admin/resources/{id:int}",
            async (
                int id,
                ResourceUpdateIn input,
                ClaimsPrincipal principal,
                UserManager<AppUser> users,
                AppDb database,
                CancellationToken cancellationToken) =>
            {
                if (input.Title is null && input.Category is null && input.Language is null &&
                    input.Body is null && input.Duration is null && input.IsPublished is null)
                {
                    return Results.BadRequest(new { error = "At least one resource field must be provided." });
                }

                if ((input.Title is not null && !HasLength(input.Title, 200)) ||
                    (input.Category is not null && !HasLength(input.Category, 80)) ||
                    (input.Language is not null && !HasLength(input.Language, 24)) ||
                    (input.Body is not null && !HasLength(input.Body, 20000)) ||
                    (input.Duration is not null && !HasLength(input.Duration, 80)))
                {
                    return Results.BadRequest(new { error = "Resource fields must be within supported length limits." });
                }

                var resource = await database.Resources.FindAsync([id], cancellationToken);
                if (resource is null)
                    return Results.NotFound();

                var editor = await users.GetUserAsync(principal);
                if (editor is null)
                    return Results.Unauthorized();

                if (input.Title is not null)
                    resource.Title = input.Title.Trim();
                if (input.Category is not null)
                    resource.Category = input.Category.Trim();
                if (input.Language is not null)
                    resource.Language = input.Language.Trim();
                if (input.Body is not null)
                    resource.Body = input.Body.Trim();
                if (input.Duration is not null)
                    resource.Duration = input.Duration.Trim();
                if (input.IsPublished.HasValue)
                    resource.IsPublished = input.IsPublished.Value;
                resource.UpdatedUtc = DateTime.UtcNow;
                resource.UpdatedByUserId = editor.Id;

                await database.SaveChangesAsync(cancellationToken);
                return Results.Ok(new
                {
                    resource.Id,
                    resource.Title,
                    resource.Category,
                    resource.Language,
                    resource.Body,
                    resource.Duration,
                    resource.IsPublished,
                    resource.CreatedUtc,
                    resource.CreatedByUserId,
                    resource.UpdatedUtc,
                    resource.UpdatedByUserId
                });
            });
    }

    private static bool IsValid(
        string title,
        string category,
        string language,
        string body,
        string duration) =>
        HasLength(title, 200) &&
        HasLength(category, 80) &&
        HasLength(language, 24) &&
        HasLength(body, 20000) &&
        HasLength(duration, 80);

    private static bool HasLength(string value, int maximumLength) =>
        !string.IsNullOrWhiteSpace(value) && value.Trim().Length <= maximumLength;
}
