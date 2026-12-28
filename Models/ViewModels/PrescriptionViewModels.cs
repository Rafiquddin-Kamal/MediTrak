using System.ComponentModel.DataAnnotations;

namespace MediTrack.Web.Models.ViewModels;

/// <summary>One row of the form. A row with nothing filled in is ignored.</summary>
public class PrescriptionItemForm
{
    public string? MedicineId { get; set; }

    [StringLength(100)]
    public string? Dosage { get; set; }

    [StringLength(100)]
    public string? Frequency { get; set; }

    [Range(1, 365)]
    public int? DurationDays { get; set; }

    [Range(1, 1000)]
    public int? Quantity { get; set; }

    [StringLength(300)]
    public string? Instructions { get; set; }

    public bool IsEmpty => string.IsNullOrWhiteSpace(MedicineId) && string.IsNullOrWhiteSpace(Dosage) &&
                           string.IsNullOrWhiteSpace(Frequency) && DurationDays is null && Quantity is null && string.IsNullOrWhiteSpace(Instructions);
}

public class PrescriptionFormViewModel
{
    /// <summary>Set when editing; null for a new prescription.</summary>
    public string? Id { get; set; }

    public string EncounterId { get; set; } = string.Empty;
    public List<PrescriptionItemForm> Items { get; set; } = [];

    /// <summary>Keys of the F18 alerts the doctor ticked.</summary>
    public List<string> AcknowledgedAlerts { get; set; } = [];

    // Display only; filled by the controller.
    public string PatientName { get; set; } = string.Empty;
    public string Diagnosis { get; set; } = string.Empty;
    public int NextVersion { get; set; } = 1;
    public IReadOnlyList<Medicine> Medicines { get; set; } = [];
    public IReadOnlyList<InteractionAlert> Alerts { get; set; } = [];
}

public record PrescriptionVersionRow(string Id, int Version, string CreatedAt, bool IsLatest, bool IsShown);

public class PrescriptionDetailsViewModel
{
    public Prescription Prescription { get; set; } = new();
    public string CreatedAt { get; set; } = string.Empty;
    public bool CanEdit { get; set; }
    public IReadOnlyList<PrescriptionVersionRow> Versions { get; set; } = [];
}

public record PrescriptionListRow(string Id, string Date, string DoctorName, string Medicines, FillStatus Status);
