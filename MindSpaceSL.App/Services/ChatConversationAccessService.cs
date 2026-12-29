using Microsoft.EntityFrameworkCore;

internal sealed class ChatConversationAccessService(AppDb database)
{
    public Task<ChatConversation?> FindParticipantAsync(
        int conversationId,
        string userId,
        CancellationToken cancellationToken)
    {
        return database.ChatConversations.FirstOrDefaultAsync(
            conversation => conversation.Id == conversationId &&
                (conversation.UserId == userId || conversation.ProfessionalUserId == userId),
            cancellationToken);
    }
}
