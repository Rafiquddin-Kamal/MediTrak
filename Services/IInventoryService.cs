using MediTrack.Web.Models;

namespace MediTrack.Web.Services;

/// <summary>What a pharmacist enters for a delivered batch.</summary>
public record BatchInput(string MedicineId, string BatchNumber, int Quantity, DateOnly ExpiryDate);

public record BatchLine(InventoryBatch Batch, bool IsExpired);

/// <summary>One medicine in a pharmacy's stock. UsableQuantity leaves out expired batches.</summary>
public record StockLine(Medicine Medicine, int UsableQuantity, int ExpiredQuantity, int LowStockThreshold, bool IsLow, IReadOnlyList<BatchLine> Batches);

public record StockOverview(Pharmacy Pharmacy, IReadOnlyList<StockLine> Lines)
{
    public IEnumerable<StockLine> LowStock => Lines.Where(l => l.IsLow);
}

/// <summary>For the admin page: every pharmacist, and the pharmacy each one works at (null if none).</summary>
public record PharmacistAssignment(User Pharmacist, string? PharmacyId);

public record AssignmentOverview(IReadOnlyList<PharmacistAssignment> Pharmacists, IReadOnlyList<Pharmacy> Pharmacies);

/// <summary>F15 – one pharmacy's stock. The pharmacy always comes from the pharmacist's profile, never from the request.</summary>
public interface IInventoryService
{
    /// <summary>The active pharmacy this pharmacist is assigned to. Also used by F19.</summary>
    Task<PharmacyResult<Pharmacy>> GetOwnPharmacyAsync(RecordActor actor);

    /// <summary>F19: tells the pharmacy's pharmacists if taking out these units made the medicine low on stock. Never throws.</summary>
    Task NotifyIfStockBecameLowAsync(string pharmacyId, string medicineId, int unitsRemoved);

    /// <summary>The pharmacist's own stock, low-stock medicines first.</summary>
    Task<PharmacyResult<StockOverview>> GetOverviewAsync(RecordActor actor);

    Task<PharmacyResult<InventoryBatch>> AddBatchAsync(RecordActor actor, BatchInput input);

    /// <summary>Corrects a quantity (stock count, disposal). expectedQuantity is the one shown to the pharmacist.</summary>
    Task<PharmacyResult<InventoryBatch>> AdjustQuantityAsync(RecordActor actor, string batchId, int expectedQuantity, int newQuantity);

    Task<PharmacyResult<InventoryBatch>> DispenseAsync(RecordActor actor, string batchId, int quantity);

    Task<PharmacyResult<int>> SetLowStockThresholdAsync(RecordActor actor, string medicineId, int threshold);

    /// <summary>Admin only.</summary>
    Task<PharmacyResult<AssignmentOverview>> GetAssignmentsAsync(RecordActor actor);

    /// <summary>Admin only: sets which pharmacy a pharmacist works at.</summary>
    Task<PharmacyResult<Pharmacy>> AssignPharmacistAsync(RecordActor actor, string pharmacistUserId, string pharmacyId);
}
