using MediTrack.Web.Models;
using MediTrack.Web.Repositories;

namespace MediTrack.Web.Services;

/// <summary>Validates notification requests and delegates persistence to the repository.</summary>
public sealed class NotificationService : INotificationService
{
    private readonly IUserRepository _users;
    private readonly INotificationRepository _notifications;
    private readonly TimeProvider _clock;

    public NotificationService(IUserRepository users, INotificationRepository notifications, TimeProvider clock)
    {
        _users = users;
        _notifications = notifications;
        _clock = clock;
    }

    public async Task<Notification?> SendAsync(string recipientUserId, NotificationCategory category,
        string title, string message, string? actionUrl = null)
    {
        if (string.IsNullOrWhiteSpace(recipientUserId) || string.IsNullOrWhiteSpace(title) ||
            string.IsNullOrWhiteSpace(message)) return null;

        var recipient = await _users.GetByIdAsync(recipientUserId);
        if (recipient is null || !recipient.IsActive) return null;

        var notification = new Notification
        {
            RecipientUserId = recipientUserId,
            Category = category,
            Title = title.Trim(),
            Message = message.Trim(),
            ActionUrl = string.IsNullOrWhiteSpace(actionUrl) ? null : actionUrl.Trim(),
            CreatedAt = _clock.GetUtcNow().UtcDateTime
        };
        await _notifications.CreateAsync(notification);
        return notification;
    }

    public async Task<IReadOnlyList<Notification>> GetInboxAsync(string recipientUserId, int limit = 50)
    {
        if (string.IsNullOrWhiteSpace(recipientUserId)) return Array.Empty<Notification>();
        return await _notifications.GetForRecipientAsync(recipientUserId, limit);
    }

    public async Task<IReadOnlyList<Notification>> GetUnreadAsync(string recipientUserId, NotificationCategory category, string title)
    {
        if (string.IsNullOrWhiteSpace(recipientUserId) || string.IsNullOrWhiteSpace(title)) return Array.Empty<Notification>();
        return await _notifications.GetUnreadAsync(recipientUserId, category, title);
    }

    public Task<long> GetUnreadCountAsync(string recipientUserId)
    {
        if (string.IsNullOrWhiteSpace(recipientUserId)) return Task.FromResult(0L);
        return _notifications.CountUnreadAsync(recipientUserId);
    }

    public Task<bool> MarkAsReadAsync(string recipientUserId, string notificationId)
    {
        if (string.IsNullOrWhiteSpace(recipientUserId) || string.IsNullOrWhiteSpace(notificationId))
            return Task.FromResult(false);
        return _notifications.MarkReadAsync(recipientUserId, notificationId, _clock.GetUtcNow().UtcDateTime);
    }

    public Task<long> MarkAllAsReadAsync(string recipientUserId)
    {
        if (string.IsNullOrWhiteSpace(recipientUserId)) return Task.FromResult(0L);
        return _notifications.MarkAllReadAsync(recipientUserId, _clock.GetUtcNow().UtcDateTime);
    }
}
