namespace MediTrack.Web.Models;

// F4 – Smart Doctor Search & Earliest-Slot Finder.
// F4 only reads existing data (users, doctorProfiles, slots, hospitals): these types are not stored, so there is
// no collection, validator or index to add. The slot query uses the existing ix_slots_doctor_status_startUtc index.

/// <summary>
/// What the patient filters by. Every filter is optional; the filters given are combined with AND.
/// The service validates these values: nothing here is trusted.
/// </summary>
public sealed record DoctorSearchCriteria
{
    /// <summary>Exact specialty, compared ignoring case (chosen from the list of existing specialties).</summary>
    public string? Specialty { get; init; }

    /// <summary>Only slots at this hospital count. A doctor may work at several hospitals.</summary>
    public string? HospitalId { get; init; }

    /// <summary>Highest consultation fee the patient accepts, inclusive (fee ≤ MaxFee). Must not be negative.</summary>
    public decimal? MaxFee { get; init; }

    /// <summary>One Asia/Dhaka day, from today to the end of the booking window. Null means the whole window.</summary>
    public DateOnly? Date { get; init; }
}

/// <summary>The earliest open slot found for a doctor. Times are UTC.</summary>
public sealed record EarliestSlot(string SlotId, string HospitalId, string HospitalName, DateTime StartUtc, DateTime EndUtc);

/// <summary>One doctor in the search results, with the earliest slot that matches the filters.</summary>
public sealed record DoctorSearchResult(
    string DoctorId,
    string Name,
    string Specialty,
    decimal ConsultationFee,
    double RatingAverage,
    int RatingCount,
    EarliestSlot EarliestSlot)
{
    /// <summary>A doctor with no reviews yet (F13) is unrated: unrated doctors sort last when slots tie.</summary>
    public bool IsRated => RatingCount > 0;
}

/// <summary>A hospital the patient can choose in the filter.</summary>
public sealed record HospitalOption(string Id, string Name);

/// <summary>Values for the filter dropdowns.</summary>
public sealed record DoctorSearchFilterOptions(IReadOnlyList<string> Specialties, IReadOnlyList<HospitalOption> Hospitals);
