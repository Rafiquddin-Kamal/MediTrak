namespace MediTrack.Web.Models.ViewModels;

/// <summary>F5 – the patient's waitlist page. Display-ready values only.</summary>
public sealed class WaitlistViewModel
{
    public List<WaitlistRow> Offers { get; set; } = [];
    public List<WaitlistRow> Waiting { get; set; } = [];
    public List<WaitlistRow> Past { get; set; } = [];
}

/// <summary>OfferTime, HospitalName and HeldUntil are set only when a slot was offered.</summary>
public sealed record WaitlistRow(string Id, string DoctorId, string DoctorName, string DayLabel, string Status,
    int? Position = null, string? OfferTime = null, string? HospitalName = null, string? HeldUntil = null);
