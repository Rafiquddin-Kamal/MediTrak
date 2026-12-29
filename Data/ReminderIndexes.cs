using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Data;

/// <summary>Named F14 indexes, created by DbSeeder (and by setup-database.js).</summary>
public static class ReminderIndexes
{
    public const string AppointmentStart = "ux_reminders_appointment_startUtc";
    public const string StatusStart = "ix_reminders_status_startUtc";
    public const string AppointmentsDue = "ix_appointments_status_isActive_startUtc";

    public static async Task CreateAsync(MongoDbContext context)
    {
        await context.Reminders.Indexes.CreateManyAsync(new[]
        {
            // One reminder per appointment time, however many workers run.
            new CreateIndexModel<Reminder>(
                Builders<Reminder>.IndexKeys.Ascending(r => r.AppointmentId).Ascending(r => r.StartUtc),
                new CreateIndexOptions { Name = AppointmentStart, Unique = true }),
            new CreateIndexModel<Reminder>(
                Builders<Reminder>.IndexKeys.Ascending(r => r.Status).Ascending(r => r.StartUtc),
                new CreateIndexOptions { Name = StatusStart })
        });
        await context.Appointments.Indexes.CreateOneAsync(new CreateIndexModel<Appointment>(
            Builders<Appointment>.IndexKeys.Ascending(a => a.Status).Ascending(a => a.IsActive).Ascending(a => a.StartUtc),
            new CreateIndexOptions { Name = AppointmentsDue }));
    }
}
