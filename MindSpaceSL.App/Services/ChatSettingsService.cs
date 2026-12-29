using Microsoft.EntityFrameworkCore;

internal sealed class ChatSettingsService(AppDb database)
{
    public async Task<ChatSettingsResponse> GetAsync(string userId, CancellationToken cancellationToken)
    {
        var settings = await database.UserChatSettings.AsNoTracking()
            .FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);

        return settings is null
            ? new ChatSettingsResponse(false, false, false)
            : new ChatSettingsResponse(
                settings.ShowOnlineStatus,
                settings.ShowLastSeen,
                settings.NotificationsEnabled);
    }

    public async Task<ChatSettingsResponse> UpdateAsync(
        string userId,
        ChatSettingsIn input,
        CancellationToken cancellationToken)
    {
        var settings = await database.UserChatSettings
            .FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);

        if (settings is null)
        {
            settings = new UserChatSettings { UserId = userId };
            database.UserChatSettings.Add(settings);
        }

        settings.ShowOnlineStatus = input.ShowOnlineStatus;
        settings.ShowLastSeen = input.ShowLastSeen;
        settings.NotificationsEnabled = input.NotificationsEnabled;
        await database.SaveChangesAsync(cancellationToken);

        return new ChatSettingsResponse(
            settings.ShowOnlineStatus,
            settings.ShowLastSeen,
            settings.NotificationsEnabled);
    }
}

internal sealed record ChatSettingsResponse(
    bool ShowOnlineStatus,
    bool ShowLastSeen,
    bool NotificationsEnabled);
