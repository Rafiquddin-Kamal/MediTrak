using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;

namespace MediTrack.Web.Services;

/// <summary>
/// F15 business rules for the catalog:
///  - pharmacists and admins can search and add medicines;
///  - only admins edit, discontinue or restore one, because every pharmacy shares the catalog;
///  - generic name, brand name, strength and form are all required, and a strength contains a number;
///  - the same generic, brand, strength and form cannot be in the catalog twice, however it is typed.
/// </summary>
public class MedicineCatalogService : IMedicineCatalogService
{
    public const int MaxNameLength = 100;
    public const int MaxStrengthLength = 50;

    private readonly IMedicineRepository _medicines;
    private readonly TimeProvider _time;

    public MedicineCatalogService(IMedicineRepository medicines, TimeProvider time)
    {
        _medicines = medicines;
        _time = time;
    }

    private DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    public async Task<PharmacyResult<IReadOnlyList<Medicine>>> SearchAsync(RecordActor actor, string? text)
    {
        if (!CanUseCatalog(actor))
            return PharmacyResult<IReadOnlyList<Medicine>>.Fail(PharmacyOutcome.AccessDenied, "Only pharmacists and admins can use the medicine catalog.");

        return PharmacyResult<IReadOnlyList<Medicine>>.Ok(
            await _medicines.SearchAsync(text, includeInactive: actor.Role == Role.Admin));
    }

    public async Task<PharmacyResult<Medicine>> GetAsync(RecordActor actor, string medicineId)
    {
        if (!CanUseCatalog(actor))
            return Fail(PharmacyOutcome.AccessDenied, "Only pharmacists and admins can use the medicine catalog.");

        var medicine = ObjectId.TryParse(medicineId, out _) ? await _medicines.GetByIdAsync(medicineId) : null;
        return medicine is null
            ? Fail(PharmacyOutcome.NotFound, "Medicine not found.")
            : PharmacyResult<Medicine>.Ok(medicine);
    }

    public async Task<PharmacyResult<Medicine>> AddAsync(RecordActor actor, MedicineInput input)
    {
        if (!CanUseCatalog(actor))
            return Fail(PharmacyOutcome.AccessDenied, "Only pharmacists and admins can add medicines.");

        var error = Validate(input);
        if (error is not null)
            return Fail(PharmacyOutcome.Invalid, error);

        var medicine = new Medicine { IsActive = true, CreatedAt = UtcNow };
        Apply(medicine, input);

        return await _medicines.CreateAsync(medicine)
            ? PharmacyResult<Medicine>.Ok(medicine)
            : Fail(PharmacyOutcome.Duplicate, DuplicateMessage);
    }

    public async Task<PharmacyResult<Medicine>> UpdateAsync(RecordActor actor, string medicineId, MedicineInput input)
    {
        if (actor.Role != Role.Admin)
            return Fail(PharmacyOutcome.AccessDenied, "Only admins can edit medicines, because all pharmacies share the catalog.");

        var found = await GetAsync(actor, medicineId);
        if (!found.Succeeded) return found;

        var error = Validate(input);
        if (error is not null)
            return Fail(PharmacyOutcome.Invalid, error);

        var medicine = found.Value!;
        Apply(medicine, input);
        medicine.UpdatedAt = UtcNow;

        return await _medicines.UpdateDetailsAsync(medicine)
            ? found
            : Fail(PharmacyOutcome.Duplicate, DuplicateMessage);
    }

    public async Task<PharmacyResult<Medicine>> SetActiveAsync(RecordActor actor, string medicineId, bool isActive)
    {
        if (actor.Role != Role.Admin)
            return Fail(PharmacyOutcome.AccessDenied, "Only admins can discontinue or restore medicines.");

        var found = await GetAsync(actor, medicineId);
        if (!found.Succeeded) return found;

        if (!await _medicines.SetActiveAsync(medicineId, isActive, UtcNow))
            return Fail(PharmacyOutcome.NotFound, "Medicine not found.");

        found.Value!.IsActive = isActive;
        return found;
    }

    private const string DuplicateMessage = "This medicine is already in the catalog with the same generic name, brand, strength and form.";

    private static bool CanUseCatalog(RecordActor actor) => actor.Role is Role.Pharmacist or Role.Admin;

    private static string? Validate(MedicineInput input)
    {
        if (string.IsNullOrWhiteSpace(input.GenericName)) return "Enter the generic name.";
        if (string.IsNullOrWhiteSpace(input.BrandName)) return "Enter the brand name.";
        if (string.IsNullOrWhiteSpace(input.Strength)) return "Enter the strength, for example 500 mg.";
        if (input.GenericName.Trim().Length > MaxNameLength || input.BrandName.Trim().Length > MaxNameLength)
            return $"Names can have at most {MaxNameLength} characters.";
        if (input.DrugGroup?.Trim().Length > MaxNameLength)
            return $"The drug group can have at most {MaxNameLength} characters.";
        if (input.Strength.Trim().Length > MaxStrengthLength)
            return $"The strength can have at most {MaxStrengthLength} characters.";
        if (!input.Strength.Any(char.IsAsciiDigit)) return "The strength must include a number, for example 500 mg.";
        if (!Enum.IsDefined(input.Form)) return "Choose a valid form.";
        return null;
    }

    private static void Apply(Medicine medicine, MedicineInput input)
    {
        medicine.GenericName = input.GenericName.Trim();
        medicine.BrandName = input.BrandName.Trim();
        medicine.Strength = input.Strength.Trim();
        medicine.Form = input.Form;
        medicine.DrugGroup = string.IsNullOrWhiteSpace(input.DrugGroup) ? null : input.DrugGroup.Trim();
        medicine.NormalizedGenericName = Medicine.NormalizeName(input.GenericName);
        medicine.NormalizedBrandName = Medicine.NormalizeName(input.BrandName);
        medicine.NormalizedStrength = Medicine.NormalizeStrength(input.Strength);
    }

    private static PharmacyResult<Medicine> Fail(PharmacyOutcome outcome, string message) =>
        PharmacyResult<Medicine>.Fail(outcome, message);
}
