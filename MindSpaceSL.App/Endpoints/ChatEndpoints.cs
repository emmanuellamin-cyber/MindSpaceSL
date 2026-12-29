using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

internal static class ChatEndpoints
{
    public static void MapChatEndpoints(this WebApplication app)
    {
        app.MapGet("/api/chat/conversations",
            async (ClaimsPrincipal principal, UserManager<AppUser> users, AppDb database) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                return Results.Ok(await database.ChatConversations
                    .Where(conversation =>
                        conversation.UserId == user.Id || conversation.ProfessionalUserId == user.Id)
                    .OrderByDescending(conversation => conversation.UpdatedUtc)
                    .Select(conversation => new
                    {
                        conversation.Id,
                        conversation.Status,
                        conversation.UpdatedUtc,
                        otherParty = conversation.UserId == user.Id
                            ? database.Users.Where(candidate => candidate.Id == conversation.ProfessionalUserId)
                                .Select(candidate => candidate.DisplayName).FirstOrDefault()
                            : database.Users.Where(candidate => candidate.Id == conversation.UserId)
                                .Select(candidate => candidate.DisplayName).FirstOrDefault(),
                        referralId = conversation.ReferralId
                    })
                    .ToListAsync());
            });

        app.MapGet("/api/chat/settings",
            async (ClaimsPrincipal principal, UserManager<AppUser> users,
                ChatSettingsService settingsService, CancellationToken cancellationToken) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                return Results.Ok(await settingsService.GetAsync(user.Id, cancellationToken));
            });

        app.MapPut("/api/chat/settings",
            async (ChatSettingsIn input, ClaimsPrincipal principal, UserManager<AppUser> users,
                ChatSettingsService settingsService, CancellationToken cancellationToken) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                return Results.Ok(await settingsService.UpdateAsync(user.Id, input, cancellationToken));
            });

        app.MapGet("/api/chat/notifications",
            async (DateTimeOffset? sinceUtc, ClaimsPrincipal principal,
                UserManager<AppUser> users, AppDb database) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                var checkedAtUtc = DateTimeOffset.UtcNow;
                if (!sinceUtc.HasValue)
                    return Results.Ok(new { checkedAtUtc, messages = Array.Empty<object>() });

                var messages = await database.ChatMessages.AsNoTracking()
                    .Where(message => message.SenderUserId != user.Id &&
                        message.CreatedUtc > sinceUtc.Value.UtcDateTime &&
                        message.CreatedUtc <= checkedAtUtc.UtcDateTime &&
                        database.ChatConversations.Any(conversation =>
                            conversation.Id == message.ConversationId &&
                            (conversation.UserId == user.Id || conversation.ProfessionalUserId == user.Id)))
                    .OrderBy(message => message.CreatedUtc)
                    .Select(message => new { message.Id, message.ConversationId, message.CreatedUtc })
                    .ToListAsync();
                return Results.Ok(new { checkedAtUtc, messages });
            });

        app.MapPut("/api/chat/presence",
            async (ClaimsPrincipal principal, UserManager<AppUser> users, AppDb database) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                var now = DateTimeOffset.UtcNow;
                var presence = await database.UserChatPresence.FindAsync(user.Id);
                if (presence is null)
                {
                    database.UserChatPresence.Add(new UserChatPresence
                    {
                        UserId = user.Id,
                        LastSeenUtc = now
                    });
                }
                else
                {
                    presence.LastSeenUtc = now;
                }

                await database.SaveChangesAsync();
                return Results.Ok(new { lastSeenUtc = now });
            });

        app.MapGet("/api/chat/conversations/{id:int}/presence",
            async (int id, ClaimsPrincipal principal, UserManager<AppUser> users, AppDb database,
                ChatConversationAccessService conversationAccess, CancellationToken cancellationToken) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                var conversation = await conversationAccess.FindParticipantAsync(id, user.Id, cancellationToken);
                if (conversation is null)
                    return Results.NotFound();

                var peerId = conversation.UserId == user.Id
                    ? conversation.ProfessionalUserId
                    : conversation.UserId;
                var settings = await database.UserChatSettings.AsNoTracking()
                    .FirstOrDefaultAsync(candidate => candidate.UserId == peerId, cancellationToken);
                var presence = await database.UserChatPresence.AsNoTracking()
                    .FirstOrDefaultAsync(candidate => candidate.UserId == peerId, cancellationToken);
                var isActuallyOnline = presence is not null &&
                    presence.LastSeenUtc >= DateTimeOffset.UtcNow.AddSeconds(-60);
                var showOnlineStatus = settings?.ShowOnlineStatus ?? false;
                var showLastSeen = settings?.ShowLastSeen ?? false;
                var isOnline = isActuallyOnline && showOnlineStatus;

                return Results.Ok(new
                {
                    isOnline,
                    lastSeenUtc = !isActuallyOnline && showLastSeen ? presence?.LastSeenUtc : null,
                    statusHidden = isActuallyOnline ? !showOnlineStatus : !showLastSeen
                });
            });

        app.MapPut("/api/chat/keys",
            async (ChatPublicKeyIn input, ClaimsPrincipal principal, UserManager<AppUser> users, AppDb database) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                if (string.IsNullOrWhiteSpace(input.PublicKey) || input.PublicKey.Length > 3000 ||
                    string.IsNullOrWhiteSpace(input.Fingerprint) || input.Fingerprint.Length > 128)
                    return Results.BadRequest(new { error = "The public encryption key is invalid." });
                var existing = await database.UserEncryptionKeys.FindAsync(user.Id);
                if (existing is not null && existing.PublicKey != input.PublicKey)
                    return Results.Conflict(new
                    {
                        error = "An encryption identity already exists for this account. Use the original browser profile; key migration and recovery are not enabled in this prototype."
                    });
                if (existing is null)
                {
                    database.UserEncryptionKeys.Add(new UserEncryptionKey
                    {
                        UserId = user.Id,
                        PublicKey = input.PublicKey,
                        Fingerprint = input.Fingerprint,
                        CreatedUtc = DateTime.UtcNow
                    });
                    await database.SaveChangesAsync();
                }
                return Results.Ok(new { fingerprint = existing?.Fingerprint ?? input.Fingerprint });
            });

        app.MapGet("/api/chat/conversations/{id:int}/keys",
            async (int id, ClaimsPrincipal principal, UserManager<AppUser> users, AppDb database,
                ChatConversationAccessService conversationAccess, CancellationToken cancellationToken) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                var conversation = await conversationAccess.FindParticipantAsync(id, user.Id, cancellationToken);
                if (conversation is null)
                    return Results.NotFound();
                var peerId = conversation.UserId == user.Id
                    ? conversation.ProfessionalUserId
                    : conversation.UserId;
                var own = await database.UserEncryptionKeys.FindAsync(user.Id);
                var peer = await database.UserEncryptionKeys.FindAsync(peerId);
                return Results.Ok(new
                {
                    ownPublicKey = own?.PublicKey,
                    ownFingerprint = own?.Fingerprint,
                    peerPublicKey = peer?.PublicKey,
                    peerFingerprint = peer?.Fingerprint,
                    peerName = await database.Users.Where(candidate => candidate.Id == peerId)
                        .Select(candidate => candidate.DisplayName).FirstOrDefaultAsync(cancellationToken)
                });
            });

        app.MapGet("/api/chat/conversations/{id:int}/messages",
            async (int id, ClaimsPrincipal principal, UserManager<AppUser> users, AppDb database,
                ChatConversationAccessService conversationAccess, CancellationToken cancellationToken) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                var conversation = await conversationAccess.FindParticipantAsync(id, user.Id, cancellationToken);
                if (conversation is null)
                    return Results.NotFound();
                var messages = await database.ChatMessages.Where(message => message.ConversationId == id)
                    .OrderBy(message => message.Id)
                    .Select(message => new
                    {
                        message.Id,
                        message.SenderUserId,
                        message.Body,
                        message.Iv,
                        message.EncryptionVersion,
                        message.CreatedUtc,
                        isMine = message.SenderUserId == user.Id
                    })
                    .ToListAsync(cancellationToken);
                return Results.Ok(messages);
            });

        app.MapPost("/api/chat/conversations/{id:int}/messages",
            async (int id, ChatMessageIn input, ClaimsPrincipal principal, UserManager<AppUser> users,
                AppDb database, ChatConversationAccessService conversationAccess,
                CancellationToken cancellationToken) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                var conversation = await conversationAccess.FindParticipantAsync(id, user.Id, cancellationToken);
                if (conversation is null)
                    return Results.NotFound();
                if (conversation.Status != "Active")
                    return Results.BadRequest(new { error = "This conversation is closed." });
                if (input.EncryptionVersion != 1 || string.IsNullOrWhiteSpace(input.Body) ||
                    input.Body.Length > 12000 || string.IsNullOrWhiteSpace(input.Iv) || input.Iv.Length > 64)
                    return Results.BadRequest(new
                    {
                        error = "Only version 1 encrypted messages are accepted. Message content must be encrypted in your browser."
                    });
                var peerId = conversation.UserId == user.Id
                    ? conversation.ProfessionalUserId
                    : conversation.UserId;
                if (!await database.UserEncryptionKeys.AnyAsync(key => key.UserId == user.Id, cancellationToken) ||
                    !await database.UserEncryptionKeys.AnyAsync(key => key.UserId == peerId, cancellationToken))
                    return Results.Conflict(new
                    {
                        error = "Both participants must set up encryption before messaging."
                    });

                var message = new ChatMessage
                {
                    ConversationId = id,
                    SenderUserId = user.Id,
                    Body = input.Body,
                    Iv = input.Iv,
                    EncryptionVersion = 1,
                    CreatedUtc = DateTime.UtcNow
                };
                database.ChatMessages.Add(message);
                conversation.UpdatedUtc = DateTime.UtcNow;
                await database.SaveChangesAsync(cancellationToken);
                return Results.Ok(new { message.Id, message.CreatedUtc, message.EncryptionVersion });
            });

        app.MapPost("/api/chat/conversations/{id:int}/close",
            async (int id, ClaimsPrincipal principal, UserManager<AppUser> users, AppDb database,
                ChatConversationAccessService conversationAccess, CancellationToken cancellationToken) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                var conversation = await conversationAccess.FindParticipantAsync(id, user.Id, cancellationToken);
                if (conversation is null)
                    return Results.NotFound();
                conversation.Status = "Closed";
                conversation.UpdatedUtc = DateTime.UtcNow;
                await database.SaveChangesAsync(cancellationToken);
                return Results.Ok(new { conversation.Status });
            });

        app.MapPost("/api/safety/reports",
            async (SafetyReportIn input, ClaimsPrincipal principal, UserManager<AppUser> users,
                AppDb database, ChatConversationAccessService conversationAccess,
                CancellationToken cancellationToken) =>
            {
                var user = await users.GetUserAsync(principal);
                if (user is null)
                    return Results.Unauthorized();
                if (!input.Consent || string.IsNullOrWhiteSpace(input.SharedContent) ||
                    input.SharedContent.Length > 4000 || string.IsNullOrWhiteSpace(input.Reason) ||
                    input.Reason.Trim().Length > 500 || string.IsNullOrWhiteSpace(input.Category) ||
                    input.Category.Trim().Length > 80)
                    return Results.BadRequest(new
                    {
                        error = "Select a category, explain the concern and explicitly consent to sharing the selected message."
                    });
                var conversation = await conversationAccess.FindParticipantAsync(
                    input.ConversationId, user.Id, cancellationToken);
                if (conversation is null)
                    return Results.NotFound();
                var message = await database.ChatMessages.FirstOrDefaultAsync(candidate =>
                    candidate.Id == input.MessageId && candidate.ConversationId == input.ConversationId,
                    cancellationToken);
                if (message is null)
                    return Results.NotFound();

                var report = new SafetyReport
                {
                    ReporterUserId = user.Id,
                    ConversationId = input.ConversationId,
                    MessageId = input.MessageId,
                    Category = input.Category.Trim(),
                    SharedContent = input.SharedContent,
                    Reason = input.Reason.Trim(),
                    Status = "Open",
                    CreatedUtc = DateTime.UtcNow
                };
                database.SafetyReports.Add(report);
                await database.SaveChangesAsync(cancellationToken);
                return Results.Ok(new
                {
                    report.Id,
                    message = "Your selected message was shared with the authorised safeguarding team for review. This is not an emergency response service."
                });
            });
    }
}
