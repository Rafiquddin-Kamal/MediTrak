using System.ComponentModel.DataAnnotations;
using MediTrack.Web.Models;

namespace MediTrack.Web.Models.ViewModels;

public sealed class DoctorVerificationListItemViewModel
{
    public string DoctorId { get; init; } = string.Empty;
    public string DoctorName { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string Specialty { get; init; } = string.Empty;
    public string LicenceNumber { get; init; } = string.Empty;
    public DateTime? LicenceExpiryDate { get; init; }
    public DoctorVerificationStatus Status { get; init; }
    public string? Reason { get; init; }
}

public sealed class DoctorManagementViewModel
{
    public AdminDoctorCreateViewModel CreateDoctor { get; init; } = new();
    public IReadOnlyList<DoctorVerificationListItemViewModel> Doctors { get; init; } = [];
}

public sealed class DoctorVerificationDecisionViewModel
{
    [Required] public string DoctorId { get; set; } = string.Empty;
    [Required] public DoctorVerificationStatus Decision { get; set; }
    [StringLength(500)] public string? Reason { get; set; }
}
