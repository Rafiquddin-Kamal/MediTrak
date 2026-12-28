using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public interface IMedicineRepository
{
    Task<Medicine?> GetByIdAsync(string id);

    Task<List<Medicine>> GetByIdsAsync(IReadOnlyCollection<string> ids);

    /// <summary>Medicines whose generic or brand name contains the text (all of them if it is empty), by generic then brand name.</summary>
    Task<List<Medicine>> SearchAsync(string? text, bool includeInactive);

    /// <summary>F16: active medicines with the same generic name, strength and form, of any brand.</summary>
    Task<List<Medicine>> GetEquivalentsAsync(string normalizedGenericName, string normalizedStrength, MedicineForm form);

    /// <summary>Returns false if the unique index rejected it as a duplicate.</summary>
    Task<bool> CreateAsync(Medicine medicine);

    /// <summary>Saves the names, strength and form. Returns false if it does not exist or would duplicate another medicine.</summary>
    Task<bool> UpdateDetailsAsync(Medicine medicine);

    /// <summary>Discontinues or restores a medicine; returns false if it does not exist.</summary>
    Task<bool> SetActiveAsync(string id, bool isActive, DateTime updatedAtUtc);
}
