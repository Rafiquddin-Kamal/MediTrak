using MediTrack.Web.Models;
using MediTrack.Web.Repositories;

namespace MediTrack.Web.Services;

/// <summary>A medicine a pharmacy can hand out for one prescription item.</summary>
public record DispenseOption(string MedicineId, string Name, int Available, bool IsSubstitute);

/// <summary>
/// The substitute rule, shared by F16 (what is shown) and F19 (what may be handed out):
///  - the prescribed brand is used while the pharmacy has any usable stock of it;
///  - only when it has none, another active brand with the same generic name, strength and form is offered.
/// A different strength or form is never offered.
/// </summary>
public static class MedicineSubstitution
{
    /// <summary>The other brands of each prescribed medicine, by prescribed medicine id.</summary>
    public static async Task<Dictionary<string, List<Medicine>>> GetEquivalentsAsync(IMedicineRepository medicines, IEnumerable<PrescriptionItem> items)
    {
        var result = new Dictionary<string, List<Medicine>>();
        foreach (var item in items)
            result[item.MedicineId] = (await medicines.GetEquivalentsAsync(
                Medicine.NormalizeName(item.GenericName), Medicine.NormalizeStrength(item.Strength), item.Form))
                .Where(m => m.Id != item.MedicineId).ToList();
        return result;
    }

    /// <summary>What one pharmacy can hand out for the item, best-stocked first; empty if nothing. usable: units per medicine id.</summary>
    public static IReadOnlyList<DispenseOption> Options(PrescriptionItem item, IEnumerable<Medicine> equivalents, IReadOnlyDictionary<string, int> usable)
    {
        var exact = usable.GetValueOrDefault(item.MedicineId);
        if (exact > 0) return [new DispenseOption(item.MedicineId, item.DisplayName, exact, false)];
        return equivalents
            .Select(m => new DispenseOption(m.Id!, m.DisplayName, usable.GetValueOrDefault(m.Id!), true))
            .Where(o => o.Available > 0)
            .OrderByDescending(o => o.Available).ThenBy(o => o.Name, StringComparer.Ordinal)
            .ToList();
    }
}
