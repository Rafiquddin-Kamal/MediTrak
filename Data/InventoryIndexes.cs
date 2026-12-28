using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Data;

/// <summary>Named F15 indexes, created by DbSeeder (and by setup-database.js).</summary>
public static class InventoryIndexes
{
    public const string MedicineIdentity = "ux_medicines_generic_strength_brand_form";
    public const string PharmacyMedicineBatch = "ux_inventory_pharmacy_medicine_batch";
    public const string PharmacyMedicineExpiry = "ix_inventory_pharmacy_medicine_expiry";
    public const string PharmacyMedicineSetting = "ux_stockSettings_pharmacy_medicine";

    public static async Task CreateAsync(MongoDbContext context)
    {
        // The same product cannot be in the catalog twice. Generic and strength come first so that
        // F16 can also use this index to find "same generic, same strength" substitutes.
        await context.Medicines.Indexes.CreateOneAsync(new CreateIndexModel<Medicine>(
            Builders<Medicine>.IndexKeys
                .Ascending(m => m.NormalizedGenericName).Ascending(m => m.NormalizedStrength)
                .Ascending(m => m.NormalizedBrandName).Ascending(m => m.Form),
            new CreateIndexOptions { Name = MedicineIdentity, Unique = true }));

        await context.InventoryBatches.Indexes.CreateManyAsync(new[]
        {
            // A pharmacy records each batch of a medicine once; another pharmacy may hold the same batch.
            new CreateIndexModel<InventoryBatch>(
                Builders<InventoryBatch>.IndexKeys
                    .Ascending(b => b.PharmacyId).Ascending(b => b.MedicineId).Ascending(b => b.BatchNumber),
                new CreateIndexOptions { Name = PharmacyMedicineBatch, Unique = true }),
            new CreateIndexModel<InventoryBatch>(
                Builders<InventoryBatch>.IndexKeys
                    .Ascending(b => b.PharmacyId).Ascending(b => b.MedicineId).Ascending(b => b.ExpiryDate),
                new CreateIndexOptions { Name = PharmacyMedicineExpiry })
        });

        // One low-stock limit per medicine in each pharmacy.
        await context.StockSettings.Indexes.CreateOneAsync(new CreateIndexModel<StockSetting>(
            Builders<StockSetting>.IndexKeys.Ascending(s => s.PharmacyId).Ascending(s => s.MedicineId),
            new CreateIndexOptions { Name = PharmacyMedicineSetting, Unique = true }));
    }
}
