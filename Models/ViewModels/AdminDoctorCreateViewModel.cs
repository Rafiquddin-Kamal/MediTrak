using System.ComponentModel.DataAnnotations;

namespace MediTrack.Web.Models.ViewModels;

public sealed class AdminDoctorCreateViewModel
{
    [Required, StringLength(100, MinimumLength = 2)]
    [Display(Name = "Full name")]
    public string Name { get; set; } = string.Empty;

    [Required, EmailAddress, StringLength(254)]
    [Display(Name = "Email address")]
    public string Email { get; set; } = string.Empty;

    [Required, StringLength(100, MinimumLength = 8)]
    [DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    [Required, Compare(nameof(Password))]
    [DataType(DataType.Password)]
    [Display(Name = "Confirm password")]
    public string ConfirmPassword { get; set; } = string.Empty;

    [Required, StringLength(100, MinimumLength = 2)]
    public string Specialty { get; set; } = string.Empty;

    [Required, StringLength(60, MinimumLength = 3)]
    [Display(Name = "Medical licence number")]
    public string LicenceNumber { get; set; } = string.Empty;

    [Required]
    [DataType(DataType.Date)]
    [Display(Name = "Medical licence expiry date")]
    public DateTime? LicenceExpiryDate { get; set; }

    [Range(typeof(decimal), "0", "1000000")]
    [Display(Name = "Consultation fee")]
    public decimal ConsultationFee { get; set; } = 1000m;
}
