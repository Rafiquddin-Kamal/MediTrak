using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Data;

/// <summary>Named F9 indexes, created by DbSeeder (and by setup-database.js). GridFS creates its own.</summary>
public static class LabIndexes
{
    public static Task CreateAsync(MongoDbContext context) =>
        context.LabOrders.Indexes.CreateManyAsync(new[]
        {
            // The same test is ordered at most once per visit, also after a double click.
            new CreateIndexModel<LabOrder>(
                Builders<LabOrder>.IndexKeys.Ascending(o => o.EncounterId).Ascending(o => o.TestKey),
                new CreateIndexOptions<LabOrder>
                {
                    Name = "ux_labOrders_encounter_test", Unique = true,
                    PartialFilterExpression = Builders<LabOrder>.Filter.Eq(o => o.Source, LabSource.Ordered)
                }),
            new CreateIndexModel<LabOrder>(
                Builders<LabOrder>.IndexKeys.Ascending(o => o.PatientId).Descending(o => o.CreatedAt),
                new CreateIndexOptions { Name = "ix_labOrders_patient_createdAt" }),
            new CreateIndexModel<LabOrder>(
                Builders<LabOrder>.IndexKeys.Ascending(o => o.Status).Ascending(o => o.CreatedAt),
                new CreateIndexOptions { Name = "ix_labOrders_status_createdAt" }),
            new CreateIndexModel<LabOrder>(
                Builders<LabOrder>.IndexKeys.Ascending(o => o.DoctorId).Ascending(o => o.Status).Ascending(o => o.CreatedAt),
                new CreateIndexOptions { Name = "ix_labOrders_doctor_status_createdAt" })
        });
}
