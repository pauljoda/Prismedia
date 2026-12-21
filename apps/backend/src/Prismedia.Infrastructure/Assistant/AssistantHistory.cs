using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>
/// A title, tool result or later message can quote any earlier turn. Keep the entire conversation
/// private when any run could access adult content, including legacy mixed-mode conversations.
/// </summary>
internal static class AssistantHistory {
    internal static IQueryable<AssistantConversationRow> VisibleChats(this PrismediaDbContext db, Guid userId, bool showNsfw) {
        var owned = db.AssistantConversations.Where(chat => chat.UserId == userId);
        return showNsfw ? owned : owned.Where(chat => !db.AssistantRuns.Any(run =>
            run.ConversationId == chat.Id && !run.HideNsfw));
    }

    internal static IQueryable<AssistantRunRow> VisibleRuns(this PrismediaDbContext db, Guid userId, bool showNsfw) {
        var chats = db.VisibleChats(userId, showNsfw);
        return db.AssistantRuns.Where(run => run.UserId == userId && chats.Any(chat => chat.Id == run.ConversationId));
    }
}
