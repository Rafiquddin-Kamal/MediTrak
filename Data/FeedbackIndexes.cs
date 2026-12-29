using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Data;

/// <summary>Named F13 indexes, created by DbSeeder (and by setup-database.js).</summary>
public static class FeedbackIndexes
{
    public static Task CreateAsync(MongoDbContext context) =>
        context.Feedback.Indexes.CreateManyAsync(new[]
        {
            // One review per visit, also after a double click.
            new CreateIndexModel<Feedback>(Builders<Feedback>.IndexKeys.Ascending(f => f.AppointmentId),
                new CreateIndexOptions { Name = "ux_feedback_appointment", Unique = true }),
            new CreateIndexModel<Feedback>(Builders<Feedback>.IndexKeys.Ascending(f => f.DoctorId).Ascending(f => f.IsHidden).Descending(f => f.CreatedAt),
                new CreateIndexOptions { Name = "ix_feedback_doctor_isHidden_createdAt" }),
            new CreateIndexModel<Feedback>(Builders<Feedback>.IndexKeys.Ascending(f => f.PatientId),
                new CreateIndexOptions { Name = "ix_feedback_patient" }),
            new CreateIndexModel<Feedback>(Builders<Feedback>.IndexKeys.Ascending(f => f.IsHidden).Descending(f => f.CreatedAt),
                new CreateIndexOptions { Name = "ix_feedback_isHidden_createdAt" })
        });
}
