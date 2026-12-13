using MediTrack.Web.Models;

namespace MediTrack.Web.Services;

/// <summary>Shared in-app notification operations used by future feature services.</summary>
public interface INotificationService
{
    Task<Notification?> SendAsync(string recipientUserId, NotificationCategory category,
        string title, string message, string? actionUrl = null);
    Task<IReadOnlyList<Notification>> GetInboxAsync(string recipientUserId, int limit = 50);
    Task<long> GetUnreadCountAsync(string recipientUserId);

    /// <summary>Unread notifications of one kind (category and title), newest first. Used for the cancellation notice after login.</summary>
    Task<IReadOnlyList<Notification>> GetUnreadAsync(string recipientUserId, NotificationCategory category, string title);
    Task<bool> MarkAsReadAsync(string recipientUserId, string notificationId);
    Task<long> MarkAllAsReadAsync(string recipientUserId);
}
