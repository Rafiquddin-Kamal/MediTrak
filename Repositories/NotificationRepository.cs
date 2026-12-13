using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

/// <summary>All persistence operations for the per-user in-app notification inbox.</summary>
public sealed class NotificationRepository : INotificationRepository
{
    private readonly IMongoCollection<Notification> _notifications;

    public NotificationRepository(MongoDbContext context) => _notifications = context.Notifications;

    public Task CreateAsync(Notification notification) => _notifications.InsertOneAsync(notification);

    public Task<List<Notification>> GetForRecipientAsync(string recipientUserId, int limit = 50)
    {
        var safeLimit = Math.Clamp(limit, 1, 200);
        return _notifications.Find(n => n.RecipientUserId == recipientUserId)
            .SortByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id)
            .Limit(safeLimit)
            .ToListAsync();
    }

    public Task<List<Notification>> GetUnreadAsync(string recipientUserId, NotificationCategory category, string title, int limit = 20) =>
        _notifications.Find(n => n.RecipientUserId == recipientUserId && !n.IsRead && n.Category == category && n.Title == title)
            .SortByDescending(n => n.CreatedAt)
            .Limit(Math.Clamp(limit, 1, 100))
            .ToListAsync();

    public Task<long> CountUnreadAsync(string recipientUserId) =>
        _notifications.CountDocumentsAsync(n => n.RecipientUserId == recipientUserId && !n.IsRead);

    public async Task<bool> MarkReadAsync(string recipientUserId, string notificationId, DateTime readAtUtc)
    {
        var filter = Builders<Notification>.Filter.And(
            Builders<Notification>.Filter.Eq(n => n.Id, notificationId),
            Builders<Notification>.Filter.Eq(n => n.RecipientUserId, recipientUserId),
            Builders<Notification>.Filter.Eq(n => n.IsRead, false));
        var update = Builders<Notification>.Update
            .Set(n => n.IsRead, true)
            .Set(n => n.ReadAt, DateTime.SpecifyKind(readAtUtc, DateTimeKind.Utc));
        var result = await _notifications.UpdateOneAsync(filter, update);
        return result.ModifiedCount == 1;
    }

    public async Task<long> MarkAllReadAsync(string recipientUserId, DateTime readAtUtc)
    {
        var filter = Builders<Notification>.Filter.And(
            Builders<Notification>.Filter.Eq(n => n.RecipientUserId, recipientUserId),
            Builders<Notification>.Filter.Eq(n => n.IsRead, false));
        var update = Builders<Notification>.Update
            .Set(n => n.IsRead, true)
            .Set(n => n.ReadAt, DateTime.SpecifyKind(readAtUtc, DateTimeKind.Utc));
        var result = await _notifications.UpdateManyAsync(filter, update);
        return result.ModifiedCount;
    }
}
