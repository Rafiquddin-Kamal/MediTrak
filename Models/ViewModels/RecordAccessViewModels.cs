using System.ComponentModel.DataAnnotations;
using MediTrack.Web.Services;

namespace MediTrack.Web.Models.ViewModels;

public record DoctorAccessRow(string DoctorId, string DoctorName, bool HasAccess, string Detail);

public record AccessLogRow(string At, string Who, string What, bool Allowed, string Detail);

public class RecordAccessViewModel
{
    public IReadOnlyList<DoctorAccessRow> Doctors { get; set; } = [];
    public IReadOnlyList<DoctorChoice> CanBeGranted { get; set; } = [];
    public IReadOnlyList<AccessLogRow> Log { get; set; } = [];
    public int Page { get; set; } = 1;
    public bool HasMore { get; set; }
}

public class EmergencyAccessViewModel
{
    [Required]
    public string PatientId { get; set; } = string.Empty;

    [Required(ErrorMessage = "Describe the emergency.")]
    [StringLength(RecordAccessService.MaxReasonLength, MinimumLength = RecordAccessService.MinReasonLength,
        ErrorMessage = "Describe the emergency in {2} to {1} characters.")]
    [Display(Name = "Reason")]
    public string Reason { get; set; } = string.Empty;

    /// <summary>Display only; filled by the controller.</summary>
    public string PatientName { get; set; } = string.Empty;
}
