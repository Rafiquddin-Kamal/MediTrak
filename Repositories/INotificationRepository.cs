using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public interface INotificationRepository
{
    Task CreateAsync(Notification notification);
    Task<List<Notification>> GetForRecipientAsync(string recipientUserId, int limit = 50);
    Task<long> CountUnreadAsync(string recipientUserId);
    Task<bool> MarkReadAsync(string recipientUserId, string notificationId, DateTime readAtUtc);
    Task<long> MarkAllReadAsync(string recipientUserId, DateTime readAtUtc);
}
