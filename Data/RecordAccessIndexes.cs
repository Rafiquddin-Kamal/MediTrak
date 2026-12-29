using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Data;

/// <summary>Named F12 indexes, created by DbSeeder (and by setup-database.js).</summary>
public static class RecordAccessIndexes
{
    public static async Task CreateAsync(MongoDbContext context)
    {
        // One decision per patient and doctor, so "granted" and "revoked" can never both exist.
        await context.AccessConsents.Indexes.CreateOneAsync(new CreateIndexModel<AccessConsent>(
            Builders<AccessConsent>.IndexKeys.Ascending(c => c.PatientId).Ascending(c => c.DoctorId),
            new CreateIndexOptions { Name = "ux_accessConsents_patient_doctor", Unique = true }));

        await context.AccessLogs.Indexes.CreateManyAsync(new[]
        {
            new CreateIndexModel<AccessLog>(
                Builders<AccessLog>.IndexKeys.Ascending(l => l.PatientId).Descending(l => l.At),
                new CreateIndexOptions { Name = "ix_accessLogs_patient_at" }),
            // Looked up on every record view: is there a current emergency?
            new CreateIndexModel<AccessLog>(
                Builders<AccessLog>.IndexKeys.Ascending(l => l.PatientId).Ascending(l => l.ActorId).Ascending(l => l.Area).Descending(l => l.At),
                new CreateIndexOptions { Name = "ix_accessLogs_patient_actor_area_at" })
        });
    }
}
