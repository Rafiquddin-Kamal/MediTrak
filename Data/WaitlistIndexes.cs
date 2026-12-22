using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Data;

/// <summary>Named F5 indexes, created by DbSeeder (and by setup-database.js).</summary>
public static class WaitlistIndexes
{
    public const string PatientDoctorDay = "ux_waitlist_patient_doctor_day";
    public const string OfferedSlot = "ux_waitlist_offered_slot";
    public const string DoctorDayQueue = "ix_waitlist_doctor_day_status_joinedAt";

    public static Task CreateAsync(MongoDbContext context) =>
        context.WaitlistEntries.Indexes.CreateManyAsync(new[]
        {
            // A patient is in line at most once per doctor and day.
            new CreateIndexModel<WaitlistEntry>(
                Builders<WaitlistEntry>.IndexKeys.Ascending(e => e.PatientId).Ascending(e => e.DoctorId).Ascending(e => e.ClinicDate),
                new CreateIndexOptions<WaitlistEntry>
                {
                    Name = PatientDoctorDay, Unique = true,
                    PartialFilterExpression = Builders<WaitlistEntry>.Filter.Eq(e => e.IsActive, true)
                }),
            // A slot is offered to at most one patient at a time.
            new CreateIndexModel<WaitlistEntry>(
                Builders<WaitlistEntry>.IndexKeys.Ascending(e => e.OfferedSlotId),
                new CreateIndexOptions<WaitlistEntry>
                {
                    Name = OfferedSlot, Unique = true,
                    PartialFilterExpression = Builders<WaitlistEntry>.Filter.Eq(e => e.Status, WaitlistStatus.Offered)
                }),
            new CreateIndexModel<WaitlistEntry>(
                Builders<WaitlistEntry>.IndexKeys.Ascending(e => e.DoctorId).Ascending(e => e.ClinicDate)
                    .Ascending(e => e.Status).Ascending(e => e.JoinedAt),
                new CreateIndexOptions { Name = DoctorDayQueue })
        });
}
