using MediTrack.Web.Models;

namespace MediTrack.Web.Services;

/// <summary>
/// F4 – Smart Doctor Search & Earliest-Slot Finder. Owns every search rule; the controller only translates results.
/// Patients only (README 5.5). Results reuse <see cref="AppointmentResult{T}"/> because booking goes through F2.
/// </summary>
public interface IDoctorSearchService
{
    /// <summary>Today in Asia/Dhaka: the earliest day that can be searched.</summary>
    DateOnly FirstSearchDay { get; }

    /// <summary>The Dhaka day the booking window ends on: the latest day that can be searched.</summary>
    DateOnly LastSearchDay { get; }

    /// <summary>The specialties of approved doctors and the active hospitals, for the filter dropdowns.</summary>
    Task<AppointmentResult<DoctorSearchFilterOptions>> GetFilterOptionsAsync(RecordActor actor);

    /// <summary>
    /// Approved, active doctors with at least one open slot matching the filters, ranked by earliest slot,
    /// then rating (unrated last), then name.
    /// </summary>
    Task<AppointmentResult<IReadOnlyList<DoctorSearchResult>>> SearchAsync(RecordActor actor, DoctorSearchCriteria criteria);

    /// <summary>
    /// "Book earliest available": books the earliest slot the patient was shown through F2's booking rules.
    /// If it has just gone, says so; it never books a different time without asking.
    /// </summary>
    Task<AppointmentResult<Appointment>> BookEarliestAsync(RecordActor actor, string slotId);
}
