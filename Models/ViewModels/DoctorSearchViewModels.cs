using System.ComponentModel.DataAnnotations;
using MediTrack.Web.Models;

namespace MediTrack.Web.Models.ViewModels;

// F4 – Smart Doctor Search & Earliest-Slot Finder. Display-ready values only: dates are already in clinic time.

/// <summary>
/// The filters, read from the query string (GET), so a search can be bookmarked or shared.
/// The attributes only catch malformed input; the service validates the values.
/// </summary>
public sealed class DoctorSearchFormModel
{
    [Display(Name = "Specialty")]
    [StringLength(100)]
    public string? Specialty { get; set; }

    [Display(Name = "Hospital")]
    public string? HospitalId { get; set; }

    [Display(Name = "Maximum fee (৳)")]
    [Range(typeof(decimal), "0", "1000000", ErrorMessage = "Enter a maximum fee of 0 or more.")]
    public decimal? MaxFee { get; set; }

    [Display(Name = "Date")]
    public DateOnly? Date { get; set; }

    public bool HasAny => !string.IsNullOrWhiteSpace(Specialty) || !string.IsNullOrWhiteSpace(HospitalId) || MaxFee.HasValue || Date.HasValue;

    public DoctorSearchCriteria ToCriteria() => new() { Specialty = Specialty, HospitalId = HospitalId, MaxFee = MaxFee, Date = Date };
}

public sealed class DoctorSearchViewModel
{
    public DoctorSearchFormModel Filters { get; set; } = new();
    public IReadOnlyList<string> Specialties { get; set; } = [];
    public IReadOnlyList<HospitalOption> Hospitals { get; set; } = [];

    /// <summary>yyyy-MM-dd bounds for the date picker (the server checks them again).</summary>
    public string MinDate { get; set; } = string.Empty;
    public string MaxDate { get; set; } = string.Empty;
    public int WindowDays { get; set; }

    /// <summary>A filter problem: shown instead of results.</summary>
    public string? ErrorMessage { get; set; }
    public List<DoctorSearchCard> Results { get; set; } = [];
}

/// <summary>One ranked doctor with their earliest slot.</summary>
public sealed record DoctorSearchCard(
    int Rank,
    string DoctorId,
    string Name,
    string Specialty,
    string Fee,
    string RatingLabel,
    bool IsRated,
    string SlotId,
    string EarliestDay,
    string EarliestTime,
    string HospitalName);

/// <summary>What "Book earliest" posts. The filters are only carried to return to the same results after a failure.</summary>
public sealed class BookEarliestFormModel
{
    [Required]
    public string SlotId { get; set; } = string.Empty;

    [Required]
    public string DoctorId { get; set; } = string.Empty;

    public string? Specialty { get; set; }
    public string? HospitalId { get; set; }
    public decimal? MaxFee { get; set; }
    public DateOnly? Date { get; set; }
}
