using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

public sealed class ReminderRepository : IReminderRepository
{
    private const int DuplicateKeyCode = 11000;
    private static readonly ReminderStatus[] Open = [ReminderStatus.Pending, ReminderStatus.Sent];
    private readonly IMongoCollection<Reminder> _reminders;
    public ReminderRepository(MongoDbContext context) => _reminders = context.Reminders;

    public Task<List<Reminder>> GetForAppointmentsAsync(IEnumerable<string> appointmentIds)
    {
        var ids = appointmentIds.Distinct().ToList();
        return ids.Count == 0
            ? Task.FromResult(new List<Reminder>())
            : _reminders.Find(Builders<Reminder>.Filter.In(r => r.AppointmentId, ids)).ToListAsync();
    }

    public Task<List<Reminder>> GetOpenAsync() =>
        _reminders.Find(Builders<Reminder>.Filter.In(r => r.Status, Open)).SortBy(r => r.StartUtc).ToListAsync();

    public async Task<Reminder?> TryClaimAsync(Appointment appointment, DateTime staleBeforeUtc, DateTime nowUtc)
    {
        var f = Builders<Reminder>.Filter;
        var filter = f.Eq(r => r.AppointmentId, appointment.Id!) & f.Eq(r => r.StartUtc, appointment.StartUtc) &
            (f.In(r => r.Status, new[] { ReminderStatus.Confirmed, ReminderStatus.Cancelled }) |
             (f.Eq(r => r.Status, ReminderStatus.Pending) & f.Lte(r => r.AttemptedAt, staleBeforeUtc)));
        var claim = Builders<Reminder>.Update
            .SetOnInsert(r => r.PatientId, appointment.PatientId)
            .Set(r => r.Status, ReminderStatus.Pending).Set(r => r.AttemptedAt, nowUtc)
            .Set(r => r.SentAt, null).Set(r => r.ClosedAt, null).Set(r => r.NotificationId, null);
        try
        {
            return await _reminders.FindOneAndUpdateAsync(filter, claim,
                new FindOneAndUpdateOptions<Reminder> { IsUpsert = true, ReturnDocument = ReturnDocument.After });
        }
        // A reminder exists but may not be claimed: the upsert tried to insert a second one and the unique index refused.
        catch (MongoCommandException ex) when (ex.Code == DuplicateKeyCode) { return null; }
    }

    public async Task<bool> MarkSentAsync(string reminderId, string? notificationId, DateTime nowUtc)
    {
        var result = await _reminders.UpdateOneAsync(r => r.Id == reminderId && r.Status == ReminderStatus.Pending,
            Builders<Reminder>.Update.Set(r => r.Status, ReminderStatus.Sent)
                .Set(r => r.SentAt, nowUtc).Set(r => r.NotificationId, notificationId));
        return result.ModifiedCount == 1;
    }

    public async Task<bool> CloseAsync(string reminderId, ReminderStatus finalStatus, DateTime nowUtc)
    {
        var result = await _reminders.UpdateOneAsync(
            Builders<Reminder>.Filter.Eq(r => r.Id, reminderId) & Builders<Reminder>.Filter.In(r => r.Status, Open),
            Builders<Reminder>.Update.Set(r => r.Status, finalStatus).Set(r => r.ClosedAt, nowUtc));
        return result.ModifiedCount == 1;
    }
}
