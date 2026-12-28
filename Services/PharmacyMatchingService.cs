using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;

namespace MediTrack.Web.Services;

/// <summary>One prescription item at one pharmacy. Option is null when nothing suitable is in stock.</summary>
public record ItemAvailability(PrescriptionItem Item, DispenseOption? Option)
{
    public int Needed => Item.Remaining;
    public int Fillable => Math.Min(Needed, Option?.Available ?? 0);
}

/// <summary>ShareWithSubstitutes ranks the pharmacies; ExactShare counts only the prescribed brands. Both run from 0 to 1.</summary>
public record PharmacyMatch(Pharmacy Pharmacy, decimal ShareWithSubstitutes, decimal ExactShare, IReadOnlyList<ItemAvailability> Items);

public record PharmacyMatches(Prescription Prescription, IReadOnlyList<PharmacyMatch> Pharmacies);

/// <summary>F16 – Pharmacy Matching &amp; Medicine Availability.</summary>
public interface IPharmacyMatchingService
{
    /// <summary>Pharmacies that can fill at least part of the prescription, best match first.</summary>
    Task<PharmacyResult<PharmacyMatches>> FindAsync(RecordActor actor, string prescriptionId);
}

/// <summary>
/// F16 business rules:
///  - whoever may see the prescription (F17) may look for a pharmacy; it must be the latest version and not completely filled;
///  - for each medicine, the units still needed are compared with the pharmacy's non-expired stock;
///  - a pharmacy's share is the average over the medicines of "units it can hand out / units needed", so each medicine
///    counts equally whatever its quantity;
///  - ranking: share including substitutes, then share of the prescribed brands, then name;
///  - inactive pharmacies and pharmacies that can fill nothing are not listed.
/// </summary>
public class PharmacyMatchingService : IPharmacyMatchingService
{
    private readonly IPrescriptionService _prescriptions;
    private readonly IInventoryRepository _inventory;
    private readonly IMedicineRepository _medicines;
    private readonly IPharmacyRepository _pharmacies;
    private readonly TimeProvider _time;
    private readonly ClinicTime _clinicTime;

    public PharmacyMatchingService(IPrescriptionService prescriptions, IInventoryRepository inventory, IMedicineRepository medicines,
        IPharmacyRepository pharmacies, TimeProvider time, ClinicTime clinicTime)
    {
        _prescriptions = prescriptions;
        _inventory = inventory;
        _medicines = medicines;
        _pharmacies = pharmacies;
        _time = time;
        _clinicTime = clinicTime;
    }

    public async Task<PharmacyResult<PharmacyMatches>> FindAsync(RecordActor actor, string prescriptionId)
    {
        var found = await _prescriptions.GetAsync(actor, prescriptionId);
        if (!found.Succeeded) return PharmacyResult<PharmacyMatches>.Fail(found.Outcome, found.Message!);
        var prescription = found.Value!.Prescription;
        if (!prescription.IsLatest)
            return PharmacyResult<PharmacyMatches>.Fail(PharmacyOutcome.Changed, "This version was replaced. Open the latest version.");

        var needed = prescription.Items.Where(i => i.Remaining > 0).ToList();
        if (needed.Count == 0)
            return PharmacyResult<PharmacyMatches>.Fail(PharmacyOutcome.Invalid, "This prescription is already completely filled.");

        var equivalents = await MedicineSubstitution.GetEquivalentsAsync(_medicines, needed);
        var medicineIds = needed.Select(i => i.MedicineId).Concat(equivalents.Values.SelectMany(e => e).Select(m => m.Id!)).Distinct().ToList();
        var today = DateOnly.FromDateTime(_clinicTime.ToLocal(_time.GetUtcNow().UtcDateTime));
        var stock = (await _inventory.GetUsableByPharmacyAsync(medicineIds, today)).ToLookup(s => s.PharmacyId);

        var matches = (await _pharmacies.GetActiveAsync())
            .Select(p => Match(p, needed, equivalents, stock[p.Id!].ToDictionary(s => s.MedicineId, s => s.Quantity)))
            .Where(m => m.ShareWithSubstitutes > 0)
            .OrderByDescending(m => m.ShareWithSubstitutes)
            .ThenByDescending(m => m.ExactShare)
            .ThenBy(m => m.Pharmacy.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return PharmacyResult<PharmacyMatches>.Ok(new PharmacyMatches(prescription, matches));
    }

    private static PharmacyMatch Match(Pharmacy pharmacy, List<PrescriptionItem> needed,
        Dictionary<string, List<Medicine>> equivalents, Dictionary<string, int> usable)
    {
        var items = needed
            .Select(i => new ItemAvailability(i, MedicineSubstitution.Options(i, equivalents[i.MedicineId], usable).FirstOrDefault()))
            .ToList();
        return new PharmacyMatch(pharmacy, Share(items), Share(items, exactOnly: true), items);
    }

    private static decimal Share(List<ItemAvailability> items, bool exactOnly = false) =>
        items.Average(i => exactOnly && i.Option?.IsSubstitute != false ? 0m : (decimal)i.Fillable / i.Needed);
}
