using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;

namespace MediTrack.Web.Services;

/// <summary>
/// F4 – Smart Doctor Search & Earliest-Slot Finder.
/// Rules (README feature table and 5.5, team defaults Q1–Q6):
/// 1. Patients only.
/// 2. Filters are optional and combined: specialty (exact, ignoring case), hospital (where the slot is), maximum fee
///    (inclusive, not negative) and one Asia/Dhaka day from today to the end of the booking window.
/// 3. Only active, Approved doctors with at least one Open slot that starts after now and matches the filters are shown.
///    Leave has no effect until F7.
/// 4. Ranked by earliest slot, then rating (unrated doctors last), then name.
/// 5. "Book earliest" goes through F2's AppointmentService.BookAsync; if the slot has just gone, the patient is told.
/// </summary>
public sealed class DoctorSearchService : IDoctorSearchService
{
    /// <summary>Same window as F2 booking: slots are generated and bookable this many days ahead.</summary>
    public const int SearchWindowDays = AppointmentService.BookingWindowDays;

    public const string SlotGoneMessage =
        "That earliest slot was just taken by someone else. Here is the updated list – please choose again.";

    private readonly IUserRepository _users;
    private readonly IDoctorProfileRepository _doctors;
    private readonly ISlotRepository _slots;
    private readonly IHospitalRepository _hospitals;
    private readonly IAppointmentService _appointments;
    private readonly ClinicTime _clinicTime;
    private readonly TimeProvider _clock;

    public DoctorSearchService(
        IUserRepository users,
        IDoctorProfileRepository doctors,
        ISlotRepository slots,
        IHospitalRepository hospitals,
        IAppointmentService appointments,
        ClinicTime clinicTime,
        TimeProvider clock)
    {
        _users = users;
        _doctors = doctors;
        _slots = slots;
        _hospitals = hospitals;
        _appointments = appointments;
        _clinicTime = clinicTime;
        _clock = clock;
    }

    private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

    /// <summary>Today in Asia/Dhaka: the first day a patient can search.</summary>
    public DateOnly FirstSearchDay => DateOnly.FromDateTime(_clinicTime.ToLocal(UtcNow));

    /// <summary>The Dhaka day on which the booking window ends: the last day a patient can search.</summary>
    public DateOnly LastSearchDay => DateOnly.FromDateTime(_clinicTime.ToLocal(UtcNow.AddDays(SearchWindowDays)));

    public async Task<AppointmentResult<DoctorSearchFilterOptions>> GetFilterOptionsAsync(RecordActor actor)
    {
        if (actor.Role != Role.Patient)
            return Denied<DoctorSearchFilterOptions>();

        var specialties = (await _doctors.GetApprovedSpecialtiesAsync())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var hospitals = (await _hospitals.GetActiveAsync())
            .Where(h => h.Id is not null)
            .Select(h => new HospitalOption(h.Id!, h.Name))
            .OrderBy(h => h.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return AppointmentResult<DoctorSearchFilterOptions>.Ok(new DoctorSearchFilterOptions(specialties, hospitals));
    }

    public async Task<AppointmentResult<IReadOnlyList<DoctorSearchResult>>> SearchAsync(RecordActor actor, DoctorSearchCriteria criteria)
    {
        // Rule 1.
        if (actor.Role != Role.Patient)
            return Denied<IReadOnlyList<DoctorSearchResult>>();

        // Rule 2: validate the filters.
        if (criteria.MaxFee is < 0)
            return Invalid<IReadOnlyList<DoctorSearchResult>>("The maximum fee cannot be negative.");

        var hospitals = (await _hospitals.GetActiveAsync()).Where(h => h.Id is not null).ToDictionary(h => h.Id!, h => h.Name);
        var hospitalId = string.IsNullOrWhiteSpace(criteria.HospitalId) ? null : criteria.HospitalId.Trim();
        if (hospitalId is not null && (!ObjectId.TryParse(hospitalId, out _) || !hospitals.ContainsKey(hospitalId)))
            return Invalid<IReadOnlyList<DoctorSearchResult>>("Choose a hospital from the list.");

        var now = UtcNow;
        var fromUtc = now;
        var toUtc = now.AddDays(SearchWindowDays);
        if (criteria.Date is { } day)
        {
            if (day < FirstSearchDay)
                return Invalid<IReadOnlyList<DoctorSearchResult>>("The date cannot be in the past.");
            if (day > LastSearchDay)
                return Invalid<IReadOnlyList<DoctorSearchResult>>(
                    $"Appointments can be searched up to {SearchWindowDays} days ahead (until {LastSearchDay:dd MMM yyyy}).");

            // That Dhaka day, cut to the window: today starts now, the last day ends when the window does.
            var dayStartUtc = _clinicTime.ToUtc(day.ToDateTime(TimeOnly.MinValue));
            fromUtc = Max(fromUtc, dayStartUtc);
            toUtc = Min(toUtc, dayStartUtc.AddDays(1));
        }

        // Rule 3: approved doctors matching specialty and fee (in the database), whose account is active...
        var profiles = await _doctors.SearchApprovedAsync(criteria.Specialty, criteria.MaxFee);
        if (profiles.Count == 0)
            return AppointmentResult<IReadOnlyList<DoctorSearchResult>>.Ok([]);

        var users = (await _users.GetByIdsAsync(profiles.Where(p => p.Id is not null).Select(p => p.Id!)))
            .Where(u => u.IsActive && u.Role == Role.Doctor && u.Id is not null)
            .ToDictionary(u => u.Id!);
        // F7: doctors on leave will be removed here. Until F7 exists, leave has no effect (README 5.5).
        var candidates = profiles.Where(p => p.Id is not null && users.ContainsKey(p.Id)).ToDictionary(p => p.Id!);
        if (candidates.Count == 0)
            return AppointmentResult<IReadOnlyList<DoctorSearchResult>>.Ok([]);

        // ...and with an Open slot in range: doctors without one are not returned, so they are hidden.
        var earliest = await _slots.GetEarliestOpenPerDoctorAsync(candidates.Keys.ToList(), hospitalId, fromUtc, toUtc);

        var results = earliest
            .Where(s => candidates.ContainsKey(s.DoctorId))
            .Select(s =>
            {
                var profile = candidates[s.DoctorId];
                return new DoctorSearchResult(s.DoctorId, users[s.DoctorId].Name, profile.Specialty, profile.ConsultationFee,
                    profile.RatingAverage, profile.RatingCount,
                    new EarliestSlot(s.Id!, s.HospitalId, hospitals.GetValueOrDefault(s.HospitalId, "Hospital"), s.StartUtc, s.EndUtc));
            });

        return AppointmentResult<IReadOnlyList<DoctorSearchResult>>.Ok(Rank(results));
    }

    /// <summary>Rule 4: earliest slot first; on a tie rated before unrated, higher rating first; then name.</summary>
    public static IReadOnlyList<DoctorSearchResult> Rank(IEnumerable<DoctorSearchResult> results) =>
        results
            .OrderBy(r => r.EarliestSlot.StartUtc)
            .ThenByDescending(r => r.IsRated)
            .ThenByDescending(r => r.IsRated ? r.RatingAverage : 0)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.DoctorId, StringComparer.Ordinal)
            .ToList();

    public async Task<AppointmentResult<Appointment>> BookEarliestAsync(RecordActor actor, string slotId)
    {
        if (actor.Role != Role.Patient)
            return Denied<Appointment>();

        // Rule 5: F2 checks everything again (open, future, approved doctor, block, one per day, overlap) in its transaction.
        var booked = await _appointments.BookAsync(actor, slotId, null);
        return booked.Outcome is AppointmentOutcome.SlotUnavailable or AppointmentOutcome.SlotInPast
            ? AppointmentResult<Appointment>.Fail(booked.Outcome, SlotGoneMessage)
            : booked;
    }

    // ------------------------------------------------------------------ helpers

    private static AppointmentResult<T> Denied<T>() =>
        AppointmentResult<T>.Fail(AppointmentOutcome.AccessDenied, "Only patients can search for doctors.");

    private static AppointmentResult<T> Invalid<T>(string message) =>
        AppointmentResult<T>.Fail(AppointmentOutcome.Invalid, message);

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
}
