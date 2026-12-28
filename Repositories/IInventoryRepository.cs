using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

/// <summary>Non-expired units of one medicine in one pharmacy.</summary>
public record UsableStock(string PharmacyId, string MedicineId, int Quantity);

/// <summary>
/// F15 – batches and low-stock limits. Every method except GetUsableByPharmacyAsync takes the pharmacy id and
/// filters by it, so one pharmacy can never read or change another pharmacy's stock.
/// </summary>
public interface IInventoryRepository
{
    /// <summary>Null if the batch does not exist or belongs to another pharmacy.</summary>
    Task<InventoryBatch?> GetBatchAsync(string batchId, string pharmacyId);

    /// <summary>All the pharmacy's batches, expired ones included, earliest expiry first.</summary>
    Task<List<InventoryBatch>> GetBatchesAsync(string pharmacyId);

    /// <summary>Total non-expired quantity per medicine id. A medicine without usable stock may be missing: treat that as 0.</summary>
    Task<Dictionary<string, int>> GetUsableTotalsAsync(string pharmacyId, DateOnly clinicToday);

    /// <summary>F16: non-expired quantity of these medicines in every pharmacy. Combinations without usable stock are left out.</summary>
    Task<List<UsableStock>> GetUsableByPharmacyAsync(IReadOnlyCollection<string> medicineIds, DateOnly clinicToday);

    /// <summary>Returns false if the pharmacy already has this batch number for the medicine.</summary>
    Task<bool> CreateBatchAsync(InventoryBatch batch);

    /// <summary>
    /// Corrects a quantity after a stock count, delivery or disposal. Saved only if the quantity is still
    /// the one the pharmacist saw, so a sale made in the meantime is not overwritten.
    /// </summary>
    Task<bool> SetQuantityAsync(string batchId, string pharmacyId, int expectedQuantity, int newQuantity, DateTime updatedAtUtc);

    /// <summary>
    /// Takes units out in one atomic step. Returns false, changing nothing, if the batch has expired,
    /// holds too little, or belongs to another pharmacy.
    /// </summary>
    Task<bool> TryDispenseAsync(string batchId, string pharmacyId, int quantity, DateOnly clinicToday, DateTime updatedAtUtc);

    Task<List<StockSetting>> GetSettingsAsync(string pharmacyId);

    /// <summary>Creates or replaces the pharmacy's low-stock limit for a medicine.</summary>
    Task SaveThresholdAsync(string pharmacyId, string medicineId, int threshold, DateTime updatedAtUtc);
}
