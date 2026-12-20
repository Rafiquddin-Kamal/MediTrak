using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Data;

/// <summary>Named F10 indexes; also used by the test fixture through DbSeeder.</summary>
public static class QueueIndexes
{
    public const string DoctorDayToken = "ux_queue_doctor_day_token";
    public const string Appointment = "ux_queue_appointment";
    public const string DoctorDayStatus = "ix_queue_doctor_day_status";

    public static Task CreateAsync(MongoDbContext context) =>
        context.QueueTokens.Indexes.CreateManyAsync(new[]
        {
            new CreateIndexModel<QueueToken>(
                Builders<QueueToken>.IndexKeys.Ascending(t => t.DoctorId)
                    .Ascending(t => t.ClinicDate).Ascending(t => t.TokenNumber),
                new CreateIndexOptions { Unique = true, Name = DoctorDayToken }),
            new CreateIndexModel<QueueToken>(
                Builders<QueueToken>.IndexKeys.Ascending(t => t.AppointmentId),
                new CreateIndexOptions { Unique = true, Name = Appointment }),
            new CreateIndexModel<QueueToken>(
                Builders<QueueToken>.IndexKeys.Ascending(t => t.DoctorId)
                    .Ascending(t => t.ClinicDate).Ascending(t => t.Status),
                new CreateIndexOptions { Name = DoctorDayStatus })
        });
}
