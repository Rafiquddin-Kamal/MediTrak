using System.ComponentModel.DataAnnotations;

namespace MediTrack.Web.Models.ViewModels;

public class MedicineFormViewModel
{
    public string? Id { get; set; }

    [Required(ErrorMessage = "Enter the generic name."), StringLength(100), Display(Name = "Generic name")]
    public string GenericName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter the brand name."), StringLength(100), Display(Name = "Brand name")]
    public string BrandName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter the strength, for example 500 mg."), StringLength(50)]
    public string Strength { get; set; } = string.Empty;

    public MedicineForm Form { get; set; }

    [StringLength(100), Display(Name = "Drug group (optional)")]
    public string? DrugGroup { get; set; }
}

public class MedicineCatalogViewModel
{
    public string? Query { get; set; }
    public bool IsAdmin { get; set; }
    public IReadOnlyList<Medicine> Medicines { get; set; } = [];
}

public class BatchFormViewModel
{
    [Required(ErrorMessage = "Choose a medicine."), Display(Name = "Medicine")]
    public string MedicineId { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter the batch number."), StringLength(50), Display(Name = "Batch number")]
    public string BatchNumber { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter the quantity."), Range(1, 100_000)]
    public int? Quantity { get; set; }

    [Required(ErrorMessage = "Enter the expiry date."), DataType(DataType.Date), Display(Name = "Expiry date")]
    public DateOnly? ExpiryDate { get; set; }

    /// <summary>Choices for the medicine list; filled by the controller, not posted.</summary>
    public IReadOnlyList<Medicine> Medicines { get; set; } = [];
}

public record BatchRow(string Id, string BatchNumber, int Quantity, string ExpiryDate, bool IsExpired);

public record StockRow(string MedicineId, string Name, string Generic, int Usable, int Expired, int Threshold, bool IsLow, IReadOnlyList<BatchRow> Batches);

public class StockViewModel
{
    public string PharmacyName { get; set; } = string.Empty;
    public IReadOnlyList<StockRow> Rows { get; set; } = [];
    public int LowCount => Rows.Count(r => r.IsLow);
}

public record PharmacistRow(string UserId, string Name, string Email, string? PharmacyId);

public class PharmacistManagementViewModel
{
    public IReadOnlyList<PharmacistRow> Pharmacists { get; set; } = [];
    public IReadOnlyList<Pharmacy> Pharmacies { get; set; } = [];
}
