using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

internal static class ProfessionalEndpoints
{
    public static void MapProfessionalEndpoints(this WebApplication app)
    {
        app.MapPost("/api/referrals",
            async (ReferralIn input, ClaimsPrincipal principal, UserManager<AppUser> users, AppDb database) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                if (!input.Consent || string.IsNullOrWhiteSpace(input.Contact) ||
                    string.IsNullOrWhiteSpace(input.Reason))
                    return Results.BadRequest(new
                    {
                        error = "Consent, contact preference and reason are required."
                    });

                ProfessionalProfile? selectedProfile;
                if (input.ProfessionalId.HasValue)
                {
                    selectedProfile = await database.ProfessionalProfiles.FirstOrDefaultAsync(profile =>
                        profile.Id == input.ProfessionalId.Value &&
                        profile.VerificationStatus == "Approved" && profile.Available);
                    if (selectedProfile is null)
                        return Results.BadRequest(new
                        {
                            error = "The selected verified specialist is no longer available."
                        });
                }
                else
                {
                    var candidates = await database.ProfessionalProfiles
                        .Where(profile => profile.VerificationStatus == "Approved" && profile.Available)
                        .ToListAsync();
                    var terms = input.Reason.ToLowerInvariant()
                        .Split(new[] { ' ', ',', '.', ';', ':', '/', '-', '\n', '\r' },
                            StringSplitOptions.RemoveEmptyEntries)
                        .Where(term => term.Length >= 4)
                        .Distinct()
                        .ToArray();
                    selectedProfile = candidates
                        .Select(profile => new
                        {
                            Profile = profile,
                            Score = terms.Count(term =>
                                (profile.Specialty + " " + profile.ProfessionalTitle + " " + profile.Bio)
                                .Contains(term, StringComparison.OrdinalIgnoreCase))
                        })
                        .Where(match => match.Score > 0)
                        .OrderByDescending(match => match.Score)
                        .ThenBy(match => match.Profile.CreatedUtc)
                        .Select(match => match.Profile)
                        .FirstOrDefault();
                    if (selectedProfile is null)
                        return Results.BadRequest(new
                        {
                            error = "We could not find a clear expertise match. Please choose a verified specialist from the directory instead."
                        });
                }

                var referral = new Referral
                {
                    UserId = user.Id,
                    ProfessionalId = null,
                    AssignedProfessionalUserId = selectedProfile.UserId,
                    Name = InputText.Cut(input.Name, 60),
                    Contact = InputText.Cut(input.Contact, 100)!,
                    Reason = InputText.Cut(input.Reason, 1000)!,
                    Consent = true,
                    Created = DateTime.UtcNow,
                    Status = "Pending"
                };
                database.Referrals.Add(referral);
                await database.SaveChangesAsync();
                return Results.Ok(new
                {
                    referral.Id,
                    referral.Status,
                    message = "Your referral request has been sent to the selected verified specialist. You will be able to chat if they accept."
                });
            });

        app.MapPost("/api/professionals/register",
            async (ProfessionalRegisterIn input, UserManager<AppUser> users, AppDb database) =>
            {
                if (string.IsNullOrWhiteSpace(input.DisplayName) || string.IsNullOrWhiteSpace(input.Email) ||
                    string.IsNullOrWhiteSpace(input.Password) || string.IsNullOrWhiteSpace(input.ProfessionalTitle) ||
                    string.IsNullOrWhiteSpace(input.Specialty) || string.IsNullOrWhiteSpace(input.Qualifications) ||
                    string.IsNullOrWhiteSpace(input.Location) || string.IsNullOrWhiteSpace(input.Languages) ||
                    string.IsNullOrWhiteSpace(input.Bio))
                    return Results.BadRequest(new { error = "Complete all required professional and account details." });
                if (input.Bio.Trim().Length > 1200 || input.Qualifications.Trim().Length > 500)
                    return Results.BadRequest(new { error = "Please shorten your biography or qualifications." });

                var user = new AppUser
                {
                    UserName = input.Email.Trim(),
                    Email = input.Email.Trim(),
                    DisplayName = input.DisplayName.Trim(),
                    CreatedUtc = DateTime.UtcNow
                };
                var created = await users.CreateAsync(user, input.Password);
                if (!created.Succeeded)
                    return Results.BadRequest(new
                    {
                        error = string.Join(" ", created.Errors.Select(error => error.Description))
                    });
                var role = await users.AddToRoleAsync(user, "Professional");
                if (!role.Succeeded)
                {
                    await users.DeleteAsync(user);
                    return Results.Problem("Could not create the professional role.");
                }

                database.ProfessionalProfiles.Add(new ProfessionalProfile
                {
                    UserId = user.Id,
                    ProfessionalTitle = InputText.Cut(input.ProfessionalTitle, 100)!,
                    Specialty = InputText.Cut(input.Specialty, 160)!,
                    Qualifications = InputText.Cut(input.Qualifications, 500)!,
                    LicenseNumber = InputText.Cut(input.LicenseNumber, 120),
                    Location = InputText.Cut(input.Location, 120)!,
                    Languages = InputText.Cut(input.Languages, 160)!,
                    Bio = InputText.Cut(input.Bio, 1200)!,
                    VerificationEvidenceReference =
                        InputText.Cut(input.VerificationEvidenceReference, 500),
                    VerificationStatus = "Pending",
                    Available = true,
                    CreatedUtc = DateTime.UtcNow
                });

        app.MapPatch("/api/professional/verification-evidence",
                async (
                    EvidenceReferenceIn input,
                    ClaimsPrincipal principal,
                    UserManager<AppUser> users,
                    AppDb database,
                    CancellationToken cancellationToken) =>
                {
                    if (!principal.IsInRole("Professional"))
                        return Results.Forbid();
                    if (string.IsNullOrWhiteSpace(input.EvidenceReference) ||
                        input.EvidenceReference.Trim().Length > 500)
                        return Results.BadRequest(new { error = "Provide a valid secure evidence reference." });

                    var user = await users.GetUserAsync(principal);
                    if (user is null)
                        return Results.Unauthorized();
                    var profile = await database.ProfessionalProfiles.FirstOrDefaultAsync(
                        candidate => candidate.UserId == user.Id,
                        cancellationToken);
                    if (profile is null)
                        return Results.NotFound();
                    if (profile.VerificationStatus != "Pending")
                        return Results.Conflict(new { error = "Evidence can only be updated while verification is pending." });

                    profile.VerificationEvidenceReference = input.EvidenceReference.Trim();
                    await database.SaveChangesAsync(cancellationToken);
                    return Results.NoContent();
                });
                await database.SaveChangesAsync();
                return Results.Ok(new
                {
                    message = "Application submitted. Your professional account is pending administrator verification.",
                    verificationStatus = "Pending"
                });
            }).RequireRateLimiting("auth");

        app.MapGet("/api/professionals", async (AppDb database) =>
            await database.ProfessionalProfiles
                .Where(profile => profile.VerificationStatus == "Approved" && profile.Available)
                .Select(profile => new
                {
                    profile.Id,
                    name = profile.User!.DisplayName,
                    profile.ProfessionalTitle,
                    profile.Specialty,
                    profile.Qualifications,
                    profile.Location,
                    profile.Languages,
                    profile.Bio,
                    profile.VerificationStatus
                })
                .ToListAsync());

        app.MapGet("/api/professional/profile",
            async (ClaimsPrincipal principal, UserManager<AppUser> users, AppDb database) =>
            {
                if (!principal.IsInRole("Professional"))
                    return Results.Forbid();
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                var profile = await database.ProfessionalProfiles.FirstOrDefaultAsync(
                    candidate => candidate.UserId == user.Id);
                if (profile is null)
                    return Results.NotFound();
                return Results.Ok(new
                {
                    profile.Id,
                    user.DisplayName,
                    user.Email,
                    profile.ProfessionalTitle,
                    profile.Specialty,
                    profile.Qualifications,
                    profile.LicenseNumber,
                    profile.Location,
                    profile.Languages,
                    profile.Bio,
                    profile.VerificationStatus,
                    profile.Available
                });
            });

        app.MapPatch("/api/professional/availability",
            async (AvailabilityIn input, ClaimsPrincipal principal, UserManager<AppUser> users, AppDb database) =>
            {
                if (!principal.IsInRole("Professional"))
                    return Results.Forbid();
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                var profile = await database.ProfessionalProfiles.FirstOrDefaultAsync(
                    candidate => candidate.UserId == user.Id);
                if (profile is null)
                    return Results.NotFound();
                profile.Available = input.Available;
                await database.SaveChangesAsync();
                return Results.Ok(new { profile.Available });
            });

        app.MapGet("/api/professional/referrals",
            async (ClaimsPrincipal principal, UserManager<AppUser> users, AppDb database) =>
            {
                if (!principal.IsInRole("Professional"))
                    return Results.Forbid();
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                var profile = await database.ProfessionalProfiles
                    .FirstOrDefaultAsync(candidate => candidate.UserId == user.Id);
                if (profile is null || profile.VerificationStatus != "Approved")
                    return Results.Forbid();
                return Results.Ok(await database.Referrals
                    .Where(referral => referral.AssignedProfessionalUserId == user.Id)
                    .OrderByDescending(referral => referral.Created)
                    .Select(referral => new
                    {
                        referral.Id,
                        referral.Reason,
                        referral.Status,
                        referral.Created,
                        preferredName = referral.Name,
                        contactPreference = referral.Contact
                    })
                    .ToListAsync());
            });

        app.MapPost("/api/professional/referrals/{id:int}/respond",
            async (int id, ReferralResponseIn input, ClaimsPrincipal principal,
                UserManager<AppUser> users, ReferralWorkflowService referralWorkflow,
                CancellationToken cancellationToken) =>
            {
                if (!principal.IsInRole("Professional"))
                    return Results.Forbid();
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                var outcome = await referralWorkflow.RespondAsync(
                    id, user.Id, input.Accept, cancellationToken);
                return outcome switch
                {
                    ReferralResponseOutcome.Forbidden => Results.Forbid(),
                    ReferralResponseOutcome.NotFound => Results.NotFound(),
                    ReferralResponseOutcome.AlreadyActioned =>
                        Results.BadRequest(new { error = "This referral has already been actioned." }),
                    ReferralResponseOutcome.Accepted =>
                        Results.Ok(new
                        {
                            status = "Accepted",
                            message = "Referral accepted. A private chat is now available."
                        }),
                    ReferralResponseOutcome.Declined =>
                        Results.Ok(new { status = "Declined", message = "Referral declined." }),
                    _ => throw new InvalidOperationException($"Unexpected referral outcome: {outcome}.")
                };
            });

        app.MapGet("/api/my/referrals",
            async (ClaimsPrincipal principal, UserManager<AppUser> users, AppDb database) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                return Results.Ok(await database.Referrals
                    .Where(referral => referral.UserId == user.Id)
                    .OrderByDescending(referral => referral.Created)
                    .Select(referral => new
                    {
                        referral.Id,
                        referral.Reason,
                        referral.Status,
                        referral.Created,
                        specialist = database.ProfessionalProfiles
                            .Where(profile => profile.UserId == referral.AssignedProfessionalUserId)
                            .Select(profile => profile.User!.DisplayName)
                            .FirstOrDefault(),
                        conversationId = database.ChatConversations
                            .Where(conversation => conversation.ReferralId == referral.Id)
                            .Select(conversation => (int?)conversation.Id)
                            .FirstOrDefault()
                    })
                    .ToListAsync());
            });
    }
}
