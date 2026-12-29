using MediTrack.Web.Services;

namespace MediTrack.Web.Models.ViewModels;

public sealed record LabRow(string Id, string Date, string PatientName, string TestName, string DoctorName, LabStatus Status, bool IsOutside, string? Instructions);

/// <summary>A patient's lab results; EncounterId is set when only one visit is shown.</summary>
public sealed class LabListViewModel
{
    public string PatientId { get; set; } = string.Empty;
    public string PatientName { get; set; } = string.Empty;
    public bool IsOwn { get; set; }
    public string? EncounterId { get; set; }
    public string? VisitDate { get; set; }
    public bool CanOrder { get; set; }
    public string? TestName { get; set; }
    public string? Instructions { get; set; }
    public List<LabRow> Orders { get; set; } = [];
}

public sealed record LabStep(string Label, string? Detail);

public sealed class LabDetailsViewModel
{
    public LabRow Order { get; set; } = null!;
    public string PatientId { get; set; } = string.Empty;
    public string? EncounterId { get; set; }
    public List<LabStep> Steps { get; set; } = [];
    public string? FileLabel { get; set; }
    public bool CanReview { get; set; }
    public string? ReviewComment { get; set; }
}

public sealed class LabUploadViewModel
{
    public string Id { get; set; } = string.Empty;
    public LabRow? Order { get; set; }
}

public sealed class OutsideReportViewModel
{
    public string? DoctorId { get; set; }
    public string? Title { get; set; }
    public IReadOnlyList<DoctorChoice> Doctors { get; set; } = [];
}
