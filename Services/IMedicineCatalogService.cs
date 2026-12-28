using MediTrack.Web.Models;

namespace MediTrack.Web.Services;

/// <summary>What a user enters for a medicine.</summary>
public record MedicineInput(string GenericName, string BrandName, string Strength, MedicineForm Form, string? DrugGroup = null);

/// <summary>F15 – the medicine catalog shared by all pharmacies.</summary>
public interface IMedicineCatalogService
{
    /// <summary>Admins also see discontinued medicines.</summary>
    Task<PharmacyResult<IReadOnlyList<Medicine>>> SearchAsync(RecordActor actor, string? text);

    Task<PharmacyResult<Medicine>> GetAsync(RecordActor actor, string medicineId);

    Task<PharmacyResult<Medicine>> AddAsync(RecordActor actor, MedicineInput input);

    Task<PharmacyResult<Medicine>> UpdateAsync(RecordActor actor, string medicineId, MedicineInput input);

    /// <summary>Discontinues (false) or restores (true) a medicine.</summary>
    Task<PharmacyResult<Medicine>> SetActiveAsync(RecordActor actor, string medicineId, bool isActive);
}
