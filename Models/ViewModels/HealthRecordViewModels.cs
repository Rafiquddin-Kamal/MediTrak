using System.ComponentModel.DataAnnotations;

namespace MediTrack.Web.Models.ViewModels;

// ---------------------------------------------------------------- patient search (doctor)

public class PatientSearchViewModel
{
    [Display(Name = "Search by name or email")]
    [StringLength(100)]
    public string? Query { get; set; }

    public List<PatientListItem> Results { get; set; } = new();
}

public record PatientListItem(string Id, string Name, string Email);

// ---------------------------------------------------------------- record page

public class PatientRecordViewModel
{
    public string PatientId { get; set; } = string.Empty;
    public string PatientName { get; set; } = string.Empty;
    public string PatientEmail { get; set; } = string.Empty;

    /// <summary>True for doctors: shows the "New visit" and "Add history" buttons.</summary>
    public bool CanWrite { get; set; }

    public bool IsOwnRecord { get; set; }

    public List<AllergyBadge> ActiveAllergies { get; set; } = new();
    public List<TimelineRow> Timeline { get; set; } = new();
    public List<EncounterRow> Encounters { get; set; } = new();
    public List<HistoryRow> Allergies { get; set; } = new();
    public List<HistoryRow> ChronicConditions { get; set; } = new();
    public List<HistoryRow> Surgeries { get; set; } = new();
}

public record AllergyBadge(string Description, string Severity, string? Reaction);

public record TimelineRow(string Date, string Kind, string Title, string? Detail, string RecordedBy, string? EncounterId, bool IsResolved);

public record EncounterRow(
    string Id,
    string VisitDate,
    string DoctorName,
    string ChiefComplaint,
    string Diagnosis,
    bool CanEdit,
    bool IsLocked,
    string EditableUntil);

public record HistoryRow(
    string Id,
    string Description,
    string? Severity,
    string? Reaction,
    string? OnsetDate,
    string? Notes,
    string Status,
    bool IsResolved,
    string RecordedBy,
    string RecordedOn,
    string? ResolvedInfo,
    bool CanEdit,
    bool CanResolve);

/// <summary>One block of the "Medical history" tab (allergies, chronic conditions or surgeries).</summary>
public record HistorySectionViewModel(string Title, HistoryItemType Type, List<HistoryRow> Rows, string PatientId, bool CanWrite);

// ---------------------------------------------------------------- visit (encounter) form

public class EncounterFormViewModel : IValidatableObject
{
    /// <summary>Null when creating a new visit.</summary>
    public string? Id { get; set; }

    [Required]
    public string PatientId { get; set; } = string.Empty;

    public string PatientName { get; set; } = string.Empty;

    /// <summary>Clinic local time (Asia/Dhaka), from a datetime-local input.</summary>
    [Required(ErrorMessage = "Enter the visit date and time.")]
    [DataType(DataType.DateTime)]
    [Display(Name = "Visit date and time")]
    public DateTime? VisitDate { get; set; }

    [Required(ErrorMessage = "Enter the chief complaint.")]
    [StringLength(200)]
    [Display(Name = "Chief complaint")]
    public string ChiefComplaint { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter the clinical notes.")]
    [StringLength(4000)]
    [Display(Name = "Clinical notes")]
    public string Notes { get; set; } = string.Empty;

    [Range(30.0, 45.0, ErrorMessage = "Temperature must be between 30 and 45 °C.")]
    [Display(Name = "Temperature (°C)")]
    public double? TemperatureC { get; set; }

    [Range(20, 250, ErrorMessage = "Pulse must be between 20 and 250 bpm.")]
    [Display(Name = "Pulse (bpm)")]
    public int? PulseBpm { get; set; }

    [Range(50, 260, ErrorMessage = "Systolic pressure must be between 50 and 260 mmHg.")]
    [Display(Name = "Systolic BP (mmHg)")]
    public int? SystolicBp { get; set; }

    [Range(30, 160, ErrorMessage = "Diastolic pressure must be between 30 and 160 mmHg.")]
    [Display(Name = "Diastolic BP (mmHg)")]
    public int? DiastolicBp { get; set; }

    [Range(5, 60, ErrorMessage = "Respiratory rate must be between 5 and 60 per minute.")]
    [Display(Name = "Respiratory rate (/min)")]
    public int? RespiratoryRate { get; set; }

    [Range(50, 100, ErrorMessage = "SpO₂ must be between 50 and 100 %.")]
    [Display(Name = "SpO₂ (%)")]
    public int? SpO2 { get; set; }

    [Range(0.5, 400.0, ErrorMessage = "Weight must be between 0.5 and 400 kg.")]
    [Display(Name = "Weight (kg)")]
    public double? WeightKg { get; set; }

    [Range(30.0, 250.0, ErrorMessage = "Height must be between 30 and 250 cm.")]
    [Display(Name = "Height (cm)")]
    public double? HeightCm { get; set; }

    [Required(ErrorMessage = "Enter the ICD-10 diagnosis code.")]
    [RegularExpression(ClinicalCodes.Icd10Pattern, ErrorMessage = "Enter a valid ICD-10 code, for example J06.9.")]
    [Display(Name = "ICD-10 code")]
    public string DiagnosisCode { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter the diagnosis.")]
    [StringLength(200)]
    [Display(Name = "Diagnosis")]
    public string DiagnosisDescription { get; set; } = string.Empty;

    /// <summary>Shown on the edit page: when the 24-hour window closes.</summary>
    public string? EditableUntil { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (SystolicBp.HasValue != DiastolicBp.HasValue)
            yield return new ValidationResult("Enter both systolic and diastolic blood pressure, or neither.",
                new[] { nameof(SystolicBp), nameof(DiastolicBp) });
        else if (SystolicBp.HasValue && SystolicBp <= DiastolicBp)
            yield return new ValidationResult("Systolic blood pressure must be higher than diastolic.",
                new[] { nameof(SystolicBp) });
    }
}

// ---------------------------------------------------------------- visit details

public class EncounterDetailsViewModel
{
    public string Id { get; set; } = string.Empty;
    public string PatientId { get; set; } = string.Empty;
    public string PatientName { get; set; } = string.Empty;
    public string VisitDate { get; set; } = string.Empty;
    public string DoctorName { get; set; } = string.Empty;
    public string ChiefComplaint { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public string DiagnosisCode { get; set; } = string.Empty;
    public string DiagnosisDescription { get; set; } = string.Empty;
    public VitalSigns Vitals { get; set; } = new();
    public string CreatedAt { get; set; } = string.Empty;
    public string? UpdatedAt { get; set; }
    public string EditableUntil { get; set; } = string.Empty;
    public bool IsLocked { get; set; }
    public bool CanEdit { get; set; }
    /// <summary>Why the current doctor cannot edit, shown under the record.</summary>
    public string? EditBlockedReason { get; set; }
}

// ---------------------------------------------------------------- history entry form

public class HistoryItemFormViewModel : IValidatableObject
{
    public string? Id { get; set; }

    [Required]
    public string PatientId { get; set; } = string.Empty;

    public string PatientName { get; set; } = string.Empty;

    [Required]
    [Display(Name = "Type")]
    public HistoryItemType Type { get; set; } = HistoryItemType.Allergy;

    [Required(ErrorMessage = "Enter a description.")]
    [StringLength(150)]
    [Display(Name = "Description")]
    public string Description { get; set; } = string.Empty;

    [Display(Name = "Severity")]
    public AllergySeverity? Severity { get; set; }

    [StringLength(150)]
    [Display(Name = "Reaction")]
    public string? Reaction { get; set; }

    [DataType(DataType.Date)]
    [Display(Name = "Onset / procedure date")]
    public DateTime? OnsetDate { get; set; }

    [StringLength(1000)]
    [Display(Name = "Notes")]
    public string? Notes { get; set; }

    public string? EditableUntil { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Type == HistoryItemType.Allergy && Severity is null)
            yield return new ValidationResult("Choose the severity of the allergy.", new[] { nameof(Severity) });
    }
}
