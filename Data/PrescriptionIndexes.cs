using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Data;

/// <summary>Named F17, F18 and F19 indexes, created by DbSeeder (and by setup-database.js).</summary>
public static class PrescriptionIndexes
{
    public const string EncounterVersion = "ux_prescriptions_encounter_version";
    public const string EncounterLatest = "ux_prescriptions_encounter_latest";
    public const string VerificationCode = "ux_prescriptions_verificationCode";

    public static async Task CreateAsync(MongoDbContext context)
    {
        await context.Prescriptions.Indexes.CreateManyAsync(new[]
        {
            // Two simultaneous edits cannot both become version 2.
            new CreateIndexModel<Prescription>(
                Builders<Prescription>.IndexKeys.Ascending(p => p.EncounterId).Ascending(p => p.Version),
                new CreateIndexOptions { Name = EncounterVersion, Unique = true }),
            // A visit has at most one version that can be filled.
            new CreateIndexModel<Prescription>(
                Builders<Prescription>.IndexKeys.Ascending(p => p.EncounterId),
                new CreateIndexOptions<Prescription>
                {
                    Name = EncounterLatest, Unique = true,
                    PartialFilterExpression = Builders<Prescription>.Filter.Eq(p => p.IsLatest, true)
                }),
            new CreateIndexModel<Prescription>(
                Builders<Prescription>.IndexKeys.Ascending(p => p.VerificationCode),
                new CreateIndexOptions { Name = VerificationCode, Unique = true }),
            new CreateIndexModel<Prescription>(
                Builders<Prescription>.IndexKeys.Ascending(p => p.PatientId).Descending(p => p.CreatedAt),
                new CreateIndexOptions { Name = "ix_prescriptions_patient_createdAt" }),
            new CreateIndexModel<Prescription>(
                Builders<Prescription>.IndexKeys.Ascending(p => p.CreatedAt),
                new CreateIndexOptions { Name = "ix_prescriptions_createdAt" })
        });

        await context.DrugInteractions.Indexes.CreateOneAsync(new CreateIndexModel<DrugInteraction>(
            Builders<DrugInteraction>.IndexKeys.Ascending(i => i.GenericA).Ascending(i => i.GenericB),
            new CreateIndexOptions { Name = "ux_drugInteractions_pair", Unique = true }));

        await context.PharmacyOrders.Indexes.CreateManyAsync(new[]
        {
            new CreateIndexModel<PharmacyOrder>(
                Builders<PharmacyOrder>.IndexKeys.Ascending(o => o.PharmacyId).Descending(o => o.CreatedAt),
                new CreateIndexOptions { Name = "ix_pharmacyOrders_pharmacy_createdAt" }),
            new CreateIndexModel<PharmacyOrder>(
                Builders<PharmacyOrder>.IndexKeys.Ascending(o => o.PatientId).Descending(o => o.CreatedAt),
                new CreateIndexOptions { Name = "ix_pharmacyOrders_patient_createdAt" })
        });
    }
}
