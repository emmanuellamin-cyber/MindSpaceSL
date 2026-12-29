using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

internal static class AppointmentEndpoints
{
    public static void MapAppointmentEndpoints(this WebApplication app)
    {
        app.MapPut("/api/professional/time-zone",
            async (
                TimeZoneIn input,
                ClaimsPrincipal principal,
                UserManager<AppUser> users,
                AppDb database,
                CancellationToken cancellationToken) =>
            {
                var profile = await GetApprovedProfileAsync(principal, users, database, cancellationToken);
                if (profile is null)
                    return Results.Forbid();
                if (!IsValidTimeZone(input.TimeZoneId))
                    return Results.BadRequest(new { error = "Provide a valid IANA time-zone identifier." });

                profile.TimeZoneId = input.TimeZoneId.Trim();
                await database.SaveChangesAsync(cancellationToken);
                return Results.Ok(new { profile.TimeZoneId });
            });

        app.MapPost("/api/professional/availability-slots",
            async (
                AppointmentSlotIn input,
                ClaimsPrincipal principal,
                UserManager<AppUser> users,
                AppDb database,
                CancellationToken cancellationToken) =>
            {
                var profile = await GetApprovedProfileAsync(principal, users, database, cancellationToken);
                if (profile is null)
                    return Results.Forbid();

                var startsAtUtc = input.StartsAtUtc.ToUniversalTime();
                var endsAtUtc = input.EndsAtUtc.ToUniversalTime();
                var now = DateTimeOffset.UtcNow;
                if (startsAtUtc < now.AddMinutes(15) ||
                    startsAtUtc > now.AddDays(365) ||
                    endsAtUtc <= startsAtUtc ||
                    endsAtUtc - startsAtUtc > TimeSpan.FromHours(4))
                {
                    return Results.BadRequest(new
                    {
                        error = "Choose a future slot at least 15 minutes away, no more than one year out, and up to four hours long."
                    });
                }

                var overlaps = await database.AppointmentSlots.AnyAsync(slot =>
                    slot.ProfessionalProfileId == profile.Id &&
                    slot.StartsAtUtc < endsAtUtc &&
                    slot.EndsAtUtc > startsAtUtc,
                    cancellationToken);
                if (overlaps)
                    return Results.Conflict(new { error = "The slot overlaps an existing availability slot." });

                var slot = new AppointmentSlot
                {
                    ProfessionalProfileId = profile.Id,
                    StartsAtUtc = startsAtUtc,
                    EndsAtUtc = endsAtUtc,
                    CreatedUtc = now
                };
                database.AppointmentSlots.Add(slot);
                await database.SaveChangesAsync(cancellationToken);
                return Results.Created($"/api/professional/availability-slots/{slot.Id}", new
                {
                    slot.Id,
                    slot.StartsAtUtc,
                    slot.EndsAtUtc,
                    timeZoneId = profile.TimeZoneId,
                    slot.IsBooked
                });
            });

        app.MapGet("/api/professional/availability-slots",
            async (
                ClaimsPrincipal principal,
                UserManager<AppUser> users,
                AppDb database,
                CancellationToken cancellationToken) =>
            {
                var profile = await GetApprovedProfileAsync(principal, users, database, cancellationToken);
                if (profile is null)
                    return Results.Forbid();
                return Results.Ok(await database.AppointmentSlots.AsNoTracking()
                    .Where(slot => slot.ProfessionalProfileId == profile.Id)
                    .OrderBy(slot => slot.StartsAtUtc)
                    .Select(slot => new
                    {
                        slot.Id,
                        slot.StartsAtUtc,
                        slot.EndsAtUtc,
                        slot.IsBooked,
                        timeZoneId = profile.TimeZoneId
                    })
                    .ToListAsync(cancellationToken));
            });

        app.MapDelete("/api/professional/availability-slots/{id:int}",
            async (
                int id,
                ClaimsPrincipal principal,
                UserManager<AppUser> users,
                AppDb database,
                CancellationToken cancellationToken) =>
            {
                var profile = await GetApprovedProfileAsync(principal, users, database, cancellationToken);
                if (profile is null)
                    return Results.Forbid();
                var slot = await database.AppointmentSlots.FirstOrDefaultAsync(
                    candidate => candidate.Id == id && candidate.ProfessionalProfileId == profile.Id,
                    cancellationToken);
                if (slot is null)
                    return Results.NotFound();
                if (slot.IsBooked)
                    return Results.Conflict(new { error = "A booked slot cannot be removed." });
                if (await database.Appointments.AnyAsync(
                        appointment => appointment.SlotId == slot.Id,
                        cancellationToken))
                    return Results.Conflict(new { error = "A slot with appointment history cannot be removed." });
                database.AppointmentSlots.Remove(slot);
                await database.SaveChangesAsync(cancellationToken);
                return Results.NoContent();
            });

        app.MapGet("/api/professionals/{id:int}/availability-slots",
            async (
                int id,
                DateTimeOffset? fromUtc,
                DateTimeOffset? toUtc,
                AppDb database,
                CancellationToken cancellationToken) =>
            {
                var profile = await database.ProfessionalProfiles.AsNoTracking()
                    .FirstOrDefaultAsync(candidate =>
                        candidate.Id == id &&
                        candidate.VerificationStatus == "Approved" &&
                        candidate.Available,
                        cancellationToken);
                if (profile is null)
                    return Results.NotFound();

                var from = fromUtc?.ToUniversalTime() ?? DateTimeOffset.UtcNow;
                var to = toUtc?.ToUniversalTime() ?? from.AddDays(60);
                if (to <= from || to - from > TimeSpan.FromDays(90))
                    return Results.BadRequest(new { error = "The availability range must be positive and no longer than 90 days." });
                return Results.Ok(await database.AppointmentSlots.AsNoTracking()
                    .Where(slot => slot.ProfessionalProfileId == profile.Id &&
                        !slot.IsBooked &&
                        slot.StartsAtUtc >= from &&
                        slot.StartsAtUtc < to)
                    .OrderBy(slot => slot.StartsAtUtc)
                    .Select(slot => new
                    {
                        slot.Id,
                        slot.StartsAtUtc,
                        slot.EndsAtUtc,
                        timeZoneId = profile.TimeZoneId
                    })
                    .ToListAsync(cancellationToken));
            });

        app.MapPost("/api/appointments",
            async (
                BookAppointmentIn input,
                ClaimsPrincipal principal,
                UserManager<AppUser> users,
                AppDb database,
                CancellationToken cancellationToken) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                var referral = await database.Referrals.AsNoTracking()
                    .FirstOrDefaultAsync(candidate =>
                        candidate.Id == input.ReferralId &&
                        candidate.UserId == user.Id &&
                        candidate.Status == "Accepted" &&
                        candidate.AssignedProfessionalUserId != null,
                        cancellationToken);
                if (referral is null)
                    return Results.NotFound();
                var slot = await database.AppointmentSlots.AsNoTracking()
                    .Where(candidate => candidate.Id == input.SlotId)
                    .Join(database.ProfessionalProfiles.AsNoTracking(),
                        candidate => candidate.ProfessionalProfileId,
                        profile => profile.Id,
                        (candidate, profile) => new
                        {
                            Slot = candidate,
                            profile.UserId,
                            profile.TimeZoneId,
                            profile.VerificationStatus,
                            profile.Available
                        })
                    .FirstOrDefaultAsync(cancellationToken);
                if (slot is null ||
                    slot.UserId != referral.AssignedProfessionalUserId ||
                    slot.VerificationStatus != "Approved" ||
                    !slot.Available)
                    return Results.NotFound();
                if (slot.Slot.StartsAtUtc < DateTimeOffset.UtcNow.AddMinutes(15))
                    return Results.Conflict(new { error = "Only future availability slots can be booked." });
                if (await database.Appointments.AnyAsync(appointment =>
                        appointment.ReferralId == referral.Id && appointment.Status == "Scheduled",
                        cancellationToken))
                    return Results.Conflict(new { error = "This referral already has a scheduled appointment." });

                await using var transaction = database.Database.IsRelational()
                    ? await database.Database.BeginTransactionAsync(cancellationToken)
                    : null;

                var reserved = await ReserveSlotAsync(database, input.SlotId, cancellationToken);
                if (!reserved)
                    return Results.Conflict(new { error = "This availability slot has already been booked." });

                var now = DateTimeOffset.UtcNow;
                var appointment = new Appointment
                {
                    SlotId = slot.Slot.Id,
                    ReferralId = referral.Id,
                    UserId = user.Id,
                    ProfessionalUserId = referral.AssignedProfessionalUserId,
                    Status = "Scheduled",
                    CreatedUtc = now,
                    UpdatedUtc = now
                };
                database.Appointments.Add(appointment);
                try
                {
                    await database.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateException exception) when (IsScheduledReferralConflict(exception))
                {
                    if (transaction is not null)
                        await transaction.RollbackAsync(cancellationToken);
                    return Results.Conflict(new { error = "This referral already has a scheduled appointment." });
                }

                if (transaction is not null)
                    await transaction.CommitAsync(cancellationToken);
                return Results.Created($"/api/appointments/{appointment.Id}", new
                {
                    appointment.Id,
                    appointment.ReferralId,
                    appointment.SlotId,
                    appointment.Status,
                    slot.Slot.StartsAtUtc,
                    slot.Slot.EndsAtUtc,
                    timeZoneId = slot.TimeZoneId
                });
            });

        app.MapGet("/api/my/appointments",
            async (
                ClaimsPrincipal principal,
                UserManager<AppUser> users,
                AppDb database,
                CancellationToken cancellationToken) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                return Results.Ok(await database.Appointments.AsNoTracking()
                    .Where(appointment => appointment.UserId == user.Id)
                    .Join(database.AppointmentSlots.AsNoTracking(),
                        appointment => appointment.SlotId,
                        slot => slot.Id,
                        (appointment, slot) => new { appointment, slot })
                    .Join(database.ProfessionalProfiles.AsNoTracking(),
                        item => item.slot.ProfessionalProfileId,
                        profile => profile.Id,
                        (item, profile) => new
                        {
                            item.appointment.Id,
                            item.appointment.ReferralId,
                            item.appointment.Status,
                            item.slot.StartsAtUtc,
                            item.slot.EndsAtUtc,
                            timeZoneId = profile.TimeZoneId,
                            item.appointment.UpdatedUtc
                        })
                    .OrderBy(item => item.StartsAtUtc)
                    .ToListAsync(cancellationToken));
            });

        app.MapGet("/api/professional/appointments",
            async (
                ClaimsPrincipal principal,
                UserManager<AppUser> users,
                AppDb database,
                CancellationToken cancellationToken) =>
            {
                var profile = await GetApprovedProfileAsync(principal, users, database, cancellationToken);
                if (profile is null)
                    return Results.Forbid();
                return Results.Ok(await database.Appointments.AsNoTracking()
                    .Where(appointment => appointment.ProfessionalUserId == profile.UserId)
                    .Join(database.AppointmentSlots.AsNoTracking(),
                        appointment => appointment.SlotId,
                        slot => slot.Id,
                        (appointment, slot) => new
                        {
                            appointment.Id,
                            appointment.ReferralId,
                            appointment.UserId,
                            appointment.Status,
                            slot.StartsAtUtc,
                            slot.EndsAtUtc,
                            timeZoneId = profile.TimeZoneId
                        })
                    .OrderBy(item => item.StartsAtUtc)
                    .ToListAsync(cancellationToken));
            });

        app.MapPost("/api/appointments/{id:int}/cancel",
            async (
                int id,
                ClaimsPrincipal principal,
                UserManager<AppUser> users,
                AppDb database,
                CancellationToken cancellationToken) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                var appointment = await database.Appointments.FirstOrDefaultAsync(
                    candidate => candidate.Id == id && candidate.UserId == user.Id,
                    cancellationToken);
                if (appointment is null)
                    return Results.NotFound();
                if (appointment.Status != "Scheduled")
                    return Results.Conflict(new { error = "Only scheduled appointments can be cancelled." });

                var slot = await database.AppointmentSlots.FindAsync([appointment.SlotId], cancellationToken);
                if (slot is null)
                    return Results.Problem("The appointment slot is unavailable.");
                if (slot.StartsAtUtc - DateTimeOffset.UtcNow <= TimeSpan.FromHours(24))
                    return Results.Conflict(new { error = "Appointments can only be cancelled or changed at least 24 hours in advance." });

                await using var transaction = database.Database.IsRelational()
                    ? await database.Database.BeginTransactionAsync(cancellationToken)
                    : null;
                var released = await ReleaseSlotAsync(database, slot.Id, cancellationToken);
                if (!released)
                    return Results.Conflict(new { error = "The appointment slot state changed. Reload and try again." });

                appointment.Status = "Cancelled";
                appointment.CancelledByUserId = user.Id;
                appointment.UpdatedUtc = DateTimeOffset.UtcNow;
                await database.SaveChangesAsync(cancellationToken);
                if (transaction is not null)
                    await transaction.CommitAsync(cancellationToken);
                return Results.Ok(new { appointment.Id, appointment.Status, appointment.UpdatedUtc });
            });

        app.MapPut("/api/appointments/{id:int}/reschedule",
            async (
                int id,
                RescheduleAppointmentIn input,
                ClaimsPrincipal principal,
                UserManager<AppUser> users,
                AppDb database,
                CancellationToken cancellationToken) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                var appointment = await database.Appointments.FirstOrDefaultAsync(
                    candidate => candidate.Id == id && candidate.UserId == user.Id,
                    cancellationToken);
                if (appointment is null)
                    return Results.NotFound();
                if (appointment.Status != "Scheduled")
                    return Results.Conflict(new { error = "Only scheduled appointments can be rescheduled." });

                var oldSlot = await database.AppointmentSlots.FindAsync([appointment.SlotId], cancellationToken);
                if (oldSlot is null)
                    return Results.Problem("The appointment slot is unavailable.");
                if (oldSlot.StartsAtUtc - DateTimeOffset.UtcNow <= TimeSpan.FromHours(24))
                    return Results.Conflict(new { error = "Appointments can only be cancelled or changed at least 24 hours in advance." });
                if (input.SlotId == oldSlot.Id)
                    return Results.BadRequest(new { error = "Choose a different availability slot." });

                var newSlot = await database.AppointmentSlots.AsNoTracking()
                    .Where(slot => slot.Id == input.SlotId)
                    .Join(database.ProfessionalProfiles.AsNoTracking(),
                        slot => slot.ProfessionalProfileId,
                        profile => profile.Id,
                        (slot, profile) => new
                        {
                            Slot = slot,
                            profile.UserId,
                            profile.TimeZoneId,
                            profile.VerificationStatus,
                            profile.Available
                        })
                    .FirstOrDefaultAsync(cancellationToken);
                if (newSlot is null ||
                    newSlot.UserId != appointment.ProfessionalUserId ||
                    newSlot.VerificationStatus != "Approved" ||
                    !newSlot.Available)
                    return Results.NotFound();
                if (newSlot.Slot.StartsAtUtc < DateTimeOffset.UtcNow.AddMinutes(15))
                    return Results.Conflict(new { error = "Only future availability slots can be booked." });

                await using var transaction = database.Database.IsRelational()
                    ? await database.Database.BeginTransactionAsync(cancellationToken)
                    : null;
                var reserved = await ReserveSlotAsync(database, newSlot.Slot.Id, cancellationToken);
                if (!reserved)
                    return Results.Conflict(new { error = "The selected availability slot has already been booked." });
                var released = await ReleaseSlotAsync(database, oldSlot.Id, cancellationToken);
                if (!released)
                    return Results.Conflict(new { error = "The current appointment slot state changed. Reload and try again." });

                appointment.SlotId = newSlot.Slot.Id;
                appointment.UpdatedUtc = DateTimeOffset.UtcNow;
                await database.SaveChangesAsync(cancellationToken);
                if (transaction is not null)
                    await transaction.CommitAsync(cancellationToken);
                return Results.Ok(new
                {
                    appointment.Id,
                    appointment.Status,
                    newSlot.Slot.StartsAtUtc,
                    newSlot.Slot.EndsAtUtc,
                    timeZoneId = newSlot.TimeZoneId,
                    appointment.UpdatedUtc
                });
            });
    }

    private static async Task<ProfessionalProfile?> GetApprovedProfileAsync(
        ClaimsPrincipal principal,
        UserManager<AppUser> users,
        AppDb database,
        CancellationToken cancellationToken)
    {
        if (!principal.IsInRole("Professional"))
            return null;
        var user = await users.GetUserAsync(principal);
        if (user is null)
            return null;
        var profile = await database.ProfessionalProfiles.FirstOrDefaultAsync(
            candidate => candidate.UserId == user.Id,
            cancellationToken);
        return profile?.VerificationStatus == "Approved" ? profile : null;
    }

    private static async Task<bool> ReserveSlotAsync(
        AppDb database,
        int slotId,
        CancellationToken cancellationToken)
    {
        if (database.Database.IsRelational())
        {
            return await database.AppointmentSlots
                .Where(slot => slot.Id == slotId && !slot.IsBooked)
                .ExecuteUpdateAsync(setters => setters.SetProperty(slot => slot.IsBooked, true), cancellationToken) == 1;
        }

        var slot = await database.AppointmentSlots.FindAsync([slotId], cancellationToken);
        if (slot is null || slot.IsBooked)
            return false;
        slot.IsBooked = true;
        return true;
    }

    private static async Task<bool> ReleaseSlotAsync(
        AppDb database,
        int slotId,
        CancellationToken cancellationToken)
    {
        if (database.Database.IsRelational())
        {
            return await database.AppointmentSlots
                .Where(slot => slot.Id == slotId && slot.IsBooked)
                .ExecuteUpdateAsync(setters => setters.SetProperty(slot => slot.IsBooked, false), cancellationToken) == 1;
        }

        var slot = await database.AppointmentSlots.FindAsync([slotId], cancellationToken);
        if (slot is null || !slot.IsBooked)
            return false;
        slot.IsBooked = false;
        return true;
    }

    private static bool IsScheduledReferralConflict(DbUpdateException exception) =>
        exception.InnerException is PostgresException postgres &&
        postgres.SqlState == PostgresErrorCodes.UniqueViolation &&
        postgres.ConstraintName == "IX_Appointments_ReferralId_Scheduled";

    private static bool IsValidTimeZone(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId) || timeZoneId.Trim().Length > 100)
            return false;
        try
        {
            _ = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId.Trim());
            return true;
        }
        catch (TimeZoneNotFoundException)
        {
            return false;
        }
        catch (InvalidTimeZoneException)
        {
            return false;
        }
    }
}
