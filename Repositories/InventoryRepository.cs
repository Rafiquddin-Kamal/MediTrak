using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

/// <summary>F15 – all MongoDB queries for pharmacy stock.</summary>
public class InventoryRepository : IInventoryRepository
{
    private readonly IMongoCollection<InventoryBatch> _batches;
    private readonly IMongoCollection<StockSetting> _settings;

    public InventoryRepository(MongoDbContext context)
    {
        _batches = context.InventoryBatches;
        _settings = context.StockSettings;
    }

    public async Task<InventoryBatch?> GetBatchAsync(string batchId, string pharmacyId) =>
        await _batches.Find(b => b.Id == batchId && b.PharmacyId == pharmacyId).FirstOrDefaultAsync();

    public Task<List<InventoryBatch>> GetBatchesAsync(string pharmacyId) =>
        _batches.Find(b => b.PharmacyId == pharmacyId)
                .SortBy(b => b.ExpiryDate).ThenBy(b => b.BatchNumber)
                .ToListAsync();

    public async Task<Dictionary<string, int>> GetUsableTotalsAsync(string pharmacyId, DateOnly clinicToday)
    {
        var today = StoredDate(clinicToday);
        var totals = await _batches.Aggregate()
            .Match(b => b.PharmacyId == pharmacyId && b.ExpiryDate > today)
            .Group(b => b.MedicineId, g => new { MedicineId = g.Key, Total = g.Sum(b => b.Quantity) })
            .ToListAsync();
        return totals.ToDictionary(t => t.MedicineId, t => t.Total);
    }

    public async Task<List<UsableStock>> GetUsableByPharmacyAsync(IReadOnlyCollection<string> medicineIds, DateOnly clinicToday)
    {
        var today = StoredDate(clinicToday);
        var totals = await _batches.Aggregate()
            .Match(Builders<InventoryBatch>.Filter.In(b => b.MedicineId, medicineIds) &
                   Builders<InventoryBatch>.Filter.Gt(b => b.ExpiryDate, today) &
                   Builders<InventoryBatch>.Filter.Gt(b => b.Quantity, 0))
            .Group(b => new { b.PharmacyId, b.MedicineId }, g => new { g.Key, Total = g.Sum(b => b.Quantity) })
            .ToListAsync();
        return totals.Select(t => new UsableStock(t.Key.PharmacyId, t.Key.MedicineId, t.Total)).ToList();
    }

    public async Task<bool> CreateBatchAsync(InventoryBatch batch)
    {
        try
        {
            await _batches.InsertOneAsync(batch);
            return true;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    public async Task<bool> SetQuantityAsync(string batchId, string pharmacyId, int expectedQuantity, int newQuantity, DateTime updatedAtUtc)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(newQuantity);

        var result = await _batches.UpdateOneAsync(
            b => b.Id == batchId && b.PharmacyId == pharmacyId && b.Quantity == expectedQuantity,
            Builders<InventoryBatch>.Update
                .Set(b => b.Quantity, newQuantity)
                .Set(b => b.UpdatedAt, updatedAtUtc));
        return result.MatchedCount == 1;
    }

    public async Task<bool> TryDispenseAsync(string batchId, string pharmacyId, int quantity, DateOnly clinicToday, DateTime updatedAtUtc)
    {
        // A negative quantity would add stock.
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);

        // The conditions of InventoryBatch.CanDispense, repeated in the filter: MongoDB checks and deducts in
        // one step, so two simultaneous sales cannot both take the last units.
        var today = StoredDate(clinicToday);
        var result = await _batches.UpdateOneAsync(
            b => b.Id == batchId && b.PharmacyId == pharmacyId && b.Quantity >= quantity && b.ExpiryDate > today,
            Builders<InventoryBatch>.Update
                .Inc(b => b.Quantity, -quantity)
                .Set(b => b.UpdatedAt, updatedAtUtc));
        return result.MatchedCount == 1;
    }

    public Task<List<StockSetting>> GetSettingsAsync(string pharmacyId) =>
        _settings.Find(s => s.PharmacyId == pharmacyId).ToListAsync();

    public Task SaveThresholdAsync(string pharmacyId, string medicineId, int threshold, DateTime updatedAtUtc)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(threshold);

        return _settings.UpdateOneAsync(
            s => s.PharmacyId == pharmacyId && s.MedicineId == medicineId,
            Builders<StockSetting>.Update
                .Set(s => s.LowStockThreshold, threshold)
                .Set(s => s.UpdatedAt, updatedAtUtc),
            new UpdateOptions { IsUpsert = true });
    }

    /// <summary>A calendar date in the form ExpiryDate is stored: UTC midnight.</summary>
    internal static DateTime StoredDate(DateOnly date) => date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
}
