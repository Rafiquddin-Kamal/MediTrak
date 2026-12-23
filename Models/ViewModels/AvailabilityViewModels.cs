using System.ComponentModel.DataAnnotations;
using MediTrack.Web.Models;

namespace MediTrack.Web.Models.ViewModels;

public sealed class AvailabilityDashboardViewModel
{
    public DoctorVerificationStatus VerificationStatus { get; set; }
    public List<AvailabilityTemplateListItemViewModel> Templates { get; set; } = [];
    public List<Hospital> Hospitals { get; set; } = [];
    public List<UpcomingDayItem> UpcomingDays { get; set; } = [];
}

/// <summary>One upcoming clinic day on the Availability page, with a "Remove day" action unless it is already removed.</summary>
public sealed record UpcomingDayItem(string Date, string Label, int OpenCount, int BookedCount, bool IsRemoved, bool HasBlockedSlots = false);

public sealed class AvailabilityTemplateListItemViewModel
{
    public string Id { get; set; } = string.Empty;
    public string HospitalName { get; set; } = string.Empty;
    public DayOfWeek DayOfWeek { get; set; }
    public string StartTime { get; set; } = string.Empty;
    public string EndTime { get; set; } = string.Empty;
    public int SlotDurationMinutes { get; set; }
    public string BreakSummary { get; set; } = "No breaks";
    public bool IsActive { get; set; }
}

public sealed class AvailabilityTemplateEditViewModel
{
    public string? Id { get; set; }

    [Required]
    [Display(Name = "Hospital")]
    public string HospitalId { get; set; } = string.Empty;

    [Required]
    [EnumDataType(typeof(DayOfWeek))]
    [Display(Name = "Weekday")]
    public DayOfWeek DayOfWeek { get; set; }

    [Required]
    [RegularExpression(@"^(?:[01]\d|2[0-3]):[0-5]\d$", ErrorMessage = "Use 24-hour HH:mm format.")]
    [Display(Name = "Start time")]
    public string StartTime { get; set; } = "09:00";

    [Required]
    [RegularExpression(@"^(?:[01]\d|2[0-3]):[0-5]\d$", ErrorMessage = "Use 24-hour HH:mm format.")]
    [Display(Name = "End time")]
    public string EndTime { get; set; } = "17:00";

    [Range(5, 240)]
    [Display(Name = "Slot duration (minutes)")]
    public int SlotDurationMinutes { get; set; } = 30;

    [Display(Name = "Break periods (one per line: HH:mm-HH:mm)")]
    public string BreaksText { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    public List<Microsoft.AspNetCore.Mvc.Rendering.SelectListItem> HospitalOptions { get; set; } = [];

    public AvailabilityTemplate ToTemplate(string doctorId, DateTime nowUtc)
    {
        var breaks = new List<AvailabilityBreak>();
        foreach (var line in (BreaksText ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split('-', StringSplitOptions.TrimEntries);
            if (parts.Length != 2)
                throw new FormatException($"Invalid break '{line}'. Use HH:mm-HH:mm.");

            breaks.Add(new AvailabilityBreak { StartTime = parts[0], EndTime = parts[1] });
        }

        return new AvailabilityTemplate
        {
            Id = Id,
            DoctorId = doctorId,
            HospitalId = HospitalId,
            DayOfWeek = DayOfWeek,
            StartTime = StartTime,
            EndTime = EndTime,
            SlotDurationMinutes = SlotDurationMinutes,
            Breaks = breaks,
            IsActive = IsActive,
            CreatedAt = nowUtc,
            UpdatedAt = nowUtc
        };
    }

    public static AvailabilityTemplateEditViewModel FromTemplate(AvailabilityTemplate template) => new()
    {
        Id = template.Id,
        HospitalId = template.HospitalId,
        DayOfWeek = template.DayOfWeek,
        StartTime = template.StartTime,
        EndTime = template.EndTime,
        SlotDurationMinutes = template.SlotDurationMinutes,
        BreaksText = string.Join(Environment.NewLine, template.Breaks.Select(b => $"{b.StartTime}-{b.EndTime}")),
        IsActive = template.IsActive
    };
}
