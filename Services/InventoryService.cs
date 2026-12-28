using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;

namespace MediTrack.Web.Services;

/// <summary>
/// F15 business rules for stock:
///  - a pharmacist manages only the stock of the active pharmacy an admin assigned them to;
///  - a new batch needs an active medicine, a batch number, at least one unit and an expiry date after today;
///  - a pharmacy records each batch number of a medicine once;
///  - an expired batch cannot be dispensed; "today" is the date in Dhaka and a batch expires on its expiry date;
///  - a quantity never goes below zero;
///  - stock is low when the non-expired total is at or below the pharmacy's limit for that medicine;
///  - when a change makes stock low, every pharmacist of that pharmacy is notified once, not on every later sale.
/// </summary>
public class InventoryService : IInventoryService
{
    /// <summary>Used until a pharmacist sets a limit for the medicine.</summary>
    public const int DefaultLowStockThreshold = 20;

    /// <summary>Upper limit for one batch or limit: catches typing mistakes and keeps totals within an int.</summary>
    public const int MaxQuantity = 100_000;
    public const int MaxBatchNumberLength = 50;
    public const string LowStockTitle = "Low stock";
    private const int PharmacistListLimit = 200;

    private readonly IInventoryRepository _inventory;
    private readonly IMedicineRepository _medicines;
    private readonly IPharmacyRepository _pharmacies;
    private readonly IPharmacistProfileRepository _profiles;
    private readonly IUserRepository _users;
    private readonly INotificationService _notifications;
    private readonly TimeProvider _time;
    private readonly ClinicTime _clinicTime;
    private readonly ILogger<InventoryService> _logger;

    public InventoryService(
        IInventoryRepository inventory,
        IMedicineRepository medicines,
        IPharmacyRepository pharmacies,
        IPharmacistProfileRepository profiles,
        IUserRepository users,
        INotificationService notifications,
        TimeProvider time,
        ClinicTime clinicTime,
        ILogger<InventoryService> logger)
    {
        _inventory = inventory;
        _medicines = medicines;
        _pharmacies = pharmacies;
        _profiles = profiles;
        _users = users;
        _notifications = notifications;
        _time = time;
        _clinicTime = clinicTime;
        _logger = logger;
    }

    private DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    /// <summary>Today's date in Dhaka. Between midnight and 6 a.m. there, the UTC date is still yesterday.</summary>
    private DateOnly ClinicToday => DateOnly.FromDateTime(_clinicTime.ToLocal(UtcNow));

    // ---------------------------------------------------------------- reading

    public async Task<PharmacyResult<StockOverview>> GetOverviewAsync(RecordActor actor)
    {
        var own = await GetOwnPharmacyAsync(actor);
        if (!own.Succeeded) return Fail<StockOverview>(own.Outcome, own.Message!);

        var pharmacy = own.Value!;
        var batches = (await _inventory.GetBatchesAsync(pharmacy.Id!)).ToLookup(b => b.MedicineId);
        var limits = (await _inventory.GetSettingsAsync(pharmacy.Id!)).ToDictionary(s => s.MedicineId);

        // A medicine with a limit but no batches is still listed: it has run out.
        var medicineIds = batches.Select(g => g.Key).Union(limits.Keys).ToList();
        var medicines = await _medicines.GetByIdsAsync(medicineIds);
        var today = ClinicToday;

        var lines = medicines
            .Select(m => BuildLine(m, batches[m.Id!], limits.GetValueOrDefault(m.Id!), today))
            .OrderByDescending(l => l.IsLow)
            .ThenBy(l => l.Medicine.NormalizedGenericName)
            .ThenBy(l => l.Medicine.NormalizedBrandName)
            .ToList();
        return PharmacyResult<StockOverview>.Ok(new StockOverview(pharmacy, lines));
    }

    private static StockLine BuildLine(Medicine medicine, IEnumerable<InventoryBatch> batches, StockSetting? setting, DateOnly today)
    {
        var lines = batches.Select(b => new BatchLine(b, b.IsExpired(today))).ToList();
        var usable = lines.Where(l => !l.IsExpired).Sum(l => l.Batch.Quantity);
        var expired = lines.Where(l => l.IsExpired).Sum(l => l.Batch.Quantity);
        var limit = setting ?? DefaultSetting();
        return new StockLine(medicine, usable, expired, limit.LowStockThreshold, limit.IsLow(usable), lines);
    }

    // ---------------------------------------------------------------- changing stock

    public async Task<PharmacyResult<InventoryBatch>> AddBatchAsync(RecordActor actor, BatchInput input)
    {
        var own = await GetOwnPharmacyAsync(actor);
        if (!own.Succeeded) return Fail<InventoryBatch>(own.Outcome, own.Message!);

        if (string.IsNullOrWhiteSpace(input.BatchNumber))
            return Fail<InventoryBatch>(PharmacyOutcome.Invalid, "Enter the batch number.");
        if (input.BatchNumber.Trim().Length > MaxBatchNumberLength)
            return Fail<InventoryBatch>(PharmacyOutcome.Invalid, $"The batch number can have at most {MaxBatchNumberLength} characters.");
        if (input.Quantity is < 1 or > MaxQuantity)
            return Fail<InventoryBatch>(PharmacyOutcome.Invalid, $"The quantity must be between 1 and {MaxQuantity}.");

        var medicine = await FindMedicineAsync(input.MedicineId);
        if (medicine is null)
            return Fail<InventoryBatch>(PharmacyOutcome.NotFound, "Medicine not found.");
        if (!medicine.IsActive)
            return Fail<InventoryBatch>(PharmacyOutcome.Invalid, "This medicine is discontinued, so new stock cannot be added.");

        var batch = new InventoryBatch
        {
            PharmacyId = own.Value!.Id!,
            MedicineId = medicine.Id!,
            BatchNumber = InventoryBatch.NormalizeBatchNumber(input.BatchNumber),
            Quantity = input.Quantity,
            ExpiryDate = input.ExpiryDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            CreatedAt = UtcNow
        };
        if (batch.IsExpired(ClinicToday))
            return Fail<InventoryBatch>(PharmacyOutcome.Expired, "This batch has already expired. The expiry date must be after today.");

        return await _inventory.CreateBatchAsync(batch)
            ? PharmacyResult<InventoryBatch>.Ok(batch)
            : Fail<InventoryBatch>(PharmacyOutcome.Duplicate, "This batch is already recorded for this medicine. Adjust its quantity instead.");
    }

    public async Task<PharmacyResult<InventoryBatch>> AdjustQuantityAsync(RecordActor actor, string batchId, int expectedQuantity, int newQuantity)
    {
        var found = await GetOwnBatchAsync(actor, batchId);
        if (!found.Succeeded) return found;

        if (newQuantity is < 0 or > MaxQuantity)
            return Fail<InventoryBatch>(PharmacyOutcome.Invalid, $"The quantity must be between 0 and {MaxQuantity}.");

        var batch = found.Value!;
        if (!await _inventory.SetQuantityAsync(batchId, batch.PharmacyId, expectedQuantity, newQuantity, UtcNow))
            return Fail<InventoryBatch>(PharmacyOutcome.Changed, "The stock changed since you opened the page. Check the new quantity and try again.");

        batch.Quantity = newQuantity;
        if (!batch.IsExpired(ClinicToday))
            await NotifyIfStockBecameLowAsync(batch.PharmacyId, batch.MedicineId, expectedQuantity - newQuantity);
        return found;
    }

    public async Task<PharmacyResult<InventoryBatch>> DispenseAsync(RecordActor actor, string batchId, int quantity)
    {
        var found = await GetOwnBatchAsync(actor, batchId);
        if (!found.Succeeded) return found;

        var batch = found.Value!;
        var today = ClinicToday;

        // These checks give a clear message; TryDispenseAsync repeats them atomically in the database.
        if (quantity < 1)
            return Fail<InventoryBatch>(PharmacyOutcome.Invalid, "The quantity must be at least 1.");
        if (batch.IsExpired(today))
            return Fail<InventoryBatch>(PharmacyOutcome.Expired, "This batch has expired and cannot be dispensed.");
        if (!batch.CanDispense(quantity, today))
            return Fail<InventoryBatch>(PharmacyOutcome.InsufficientStock, $"Only {batch.Quantity} left in this batch.");

        if (!await _inventory.TryDispenseAsync(batchId, batch.PharmacyId, quantity, today, UtcNow))
            return Fail<InventoryBatch>(PharmacyOutcome.Changed, "The stock changed a moment ago. Check the new quantity and try again.");

        batch.Quantity -= quantity;
        await NotifyIfStockBecameLowAsync(batch.PharmacyId, batch.MedicineId, quantity);
        return found;
    }

    public async Task<PharmacyResult<int>> SetLowStockThresholdAsync(RecordActor actor, string medicineId, int threshold)
    {
        var own = await GetOwnPharmacyAsync(actor);
        if (!own.Succeeded) return Fail<int>(own.Outcome, own.Message!);

        if (threshold is < 0 or > MaxQuantity)
            return Fail<int>(PharmacyOutcome.Invalid, $"The low-stock limit must be between 0 and {MaxQuantity}.");
        if (await FindMedicineAsync(medicineId) is null)
            return Fail<int>(PharmacyOutcome.NotFound, "Medicine not found.");

        await _inventory.SaveThresholdAsync(own.Value!.Id!, medicineId, threshold, UtcNow);
        return PharmacyResult<int>.Ok(threshold);
    }

    // ---------------------------------------------------------------- pharmacist assignment

    public async Task<PharmacyResult<AssignmentOverview>> GetAssignmentsAsync(RecordActor actor)
    {
        if (actor.Role != Role.Admin)
            return Fail<AssignmentOverview>(PharmacyOutcome.AccessDenied, "Only admins can assign pharmacists to pharmacies.");

        var pharmacists = new List<PharmacistAssignment>();
        foreach (var user in await _users.SearchByRoleAsync(Role.Pharmacist, null, PharmacistListLimit))
            pharmacists.Add(new PharmacistAssignment(user, (await _profiles.GetByUserIdAsync(user.Id!))?.PharmacyId));

        return PharmacyResult<AssignmentOverview>.Ok(new AssignmentOverview(pharmacists, await _pharmacies.GetActiveAsync()));
    }

    public async Task<PharmacyResult<Pharmacy>> AssignPharmacistAsync(RecordActor actor, string pharmacistUserId, string pharmacyId)
    {
        if (actor.Role != Role.Admin)
            return Fail<Pharmacy>(PharmacyOutcome.AccessDenied, "Only admins can assign pharmacists to pharmacies.");

        var user = IsObjectId(pharmacistUserId) ? await _users.GetByIdAsync(pharmacistUserId) : null;
        if (user is null || user.Role != Role.Pharmacist)
            return Fail<Pharmacy>(PharmacyOutcome.NotFound, "Pharmacist not found.");

        var pharmacy = IsObjectId(pharmacyId) ? await _pharmacies.GetByIdAsync(pharmacyId) : null;
        if (pharmacy is null || !pharmacy.IsActive)
            return Fail<Pharmacy>(PharmacyOutcome.NotFound, "Pharmacy not found.");

        await _profiles.AssignAsync(pharmacistUserId, pharmacyId, UtcNow);
        return PharmacyResult<Pharmacy>.Ok(pharmacy);
    }

    // ---------------------------------------------------------------- helpers

    public async Task<PharmacyResult<Pharmacy>> GetOwnPharmacyAsync(RecordActor actor)
    {
        if (actor.Role != Role.Pharmacist)
            return Fail<Pharmacy>(PharmacyOutcome.AccessDenied, "Only pharmacists assigned to a pharmacy can do this.");

        var profile = await _profiles.GetByUserIdAsync(actor.Id);
        var pharmacy = profile is null ? null : await _pharmacies.GetByIdAsync(profile.PharmacyId);
        return pharmacy is null || !pharmacy.IsActive
            ? Fail<Pharmacy>(PharmacyOutcome.NotAssigned, "You are not assigned to an active pharmacy yet. Ask an admin to assign you.")
            : PharmacyResult<Pharmacy>.Ok(pharmacy);
    }

    /// <summary>Another pharmacy's batch is reported as "not found", so its existence is not revealed.</summary>
    private async Task<PharmacyResult<InventoryBatch>> GetOwnBatchAsync(RecordActor actor, string batchId)
    {
        var own = await GetOwnPharmacyAsync(actor);
        if (!own.Succeeded) return Fail<InventoryBatch>(own.Outcome, own.Message!);

        var batch = IsObjectId(batchId) ? await _inventory.GetBatchAsync(batchId, own.Value!.Id!) : null;
        return batch is null
            ? Fail<InventoryBatch>(PharmacyOutcome.NotFound, "Batch not found in your pharmacy.")
            : PharmacyResult<InventoryBatch>.Ok(batch);
    }

    private async Task<Medicine?> FindMedicineAsync(string medicineId) =>
        IsObjectId(medicineId) ? await _medicines.GetByIdAsync(medicineId) : null;

    /// <summary>
    /// Notifies only when this change crossed the limit. The stock change is already saved, so a failure here
    /// is logged and not reported as a failed sale; the stock page always shows what is low.
    /// </summary>
    public async Task NotifyIfStockBecameLowAsync(string pharmacyId, string medicineId, int unitsRemoved)
    {
        if (unitsRemoved <= 0) return;
        try
        {
            var settings = await _inventory.GetSettingsAsync(pharmacyId);
            var limit = settings.FirstOrDefault(s => s.MedicineId == medicineId) ?? DefaultSetting();
            var totals = await _inventory.GetUsableTotalsAsync(pharmacyId, ClinicToday);
            var after = totals.GetValueOrDefault(medicineId);
            if (!limit.IsLow(after) || limit.IsLow(after + unitsRemoved)) return;

            var medicine = await _medicines.GetByIdAsync(medicineId);
            var message = $"{medicine?.BrandName} {medicine?.Strength}: {after} left (limit {limit.LowStockThreshold}).";
            foreach (var profile in await _profiles.GetByPharmacyAsync(pharmacyId))
                await _notifications.SendAsync(profile.Id!, NotificationCategory.Pharmacy, LowStockTitle, message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not send the low-stock notification for medicine {MedicineId}.", medicineId);
        }
    }

    private static StockSetting DefaultSetting() => new() { LowStockThreshold = DefaultLowStockThreshold };

    private static bool IsObjectId(string? id) => ObjectId.TryParse(id, out _);

    private static PharmacyResult<T> Fail<T>(PharmacyOutcome outcome, string message) =>
        PharmacyResult<T>.Fail(outcome, message);
}
