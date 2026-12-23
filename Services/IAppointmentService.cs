using MediTrack.Web.Models;

namespace MediTrack.Web.Services;

public enum AppointmentOutcome
{
    Success,
    NotFound,
    AccessDenied,
    Invalid,
    /// <summary>The slot does not exist, is Held, Booked or Blocked, or was taken by a simultaneous booking.</summary>
    SlotUnavailable,
    /// <summary>The slot starts now or has already started.</summary>
    SlotInPast,
    DoctorNotApproved,
    /// <summary>The patient is blocked from booking (F3 sets PatientProfile.BlockedUntil).</summary>
    PatientBlocked,
    /// <summary>The patient already has an active booking with this doctor on this Dhaka day.</summary>
    AlreadyBookedThatDay,
    /// <summary>The patient already has an active booking, with any doctor, at an overlapping time.</summary>
    OverlappingBooking,
    /// <summary>The database cannot run the booking transaction (standalone MongoDB, not a replica set).</summary>
    DatabaseUnavailable,
    TooLateToChange,
    RescheduleLimitReached,
    /// <summary>F5: the patient is already waiting for this doctor and day.</summary>
    AlreadyOnWaitlist,
    /// <summary>F5: the 15-minute hold ended before the offer was accepted.</summary>
    OfferExpired
}

/// <summary>Result of an appointment operation: expected failures are returned, not thrown (same shape as RecordResult).</summary>
public sealed class AppointmentResult<T>
{
    public AppointmentOutcome Outcome { get; }
    public T? Value { get; }
    public string? Message { get; }
    public bool Succeeded => Outcome == AppointmentOutcome.Success;

    private AppointmentResult(AppointmentOutcome outcome, T? value, string? message)
    {
        Outcome = outcome;
        Value = value;
        Message = message;
    }

    public static AppointmentResult<T> Ok(T value) => new(AppointmentOutcome.Success, value, null);
    public static AppointmentResult<T> Fail(AppointmentOutcome outcome, string message) => new(outcome, default, message);
}

/// <summary>An approved, active doctor a patient can book.</summary>
public sealed record BookableDoctor(string Id, string Name, string Specialty, decimal ConsultationFee);

/// <summary>One slot shown on the booking page. Times are UTC.</summary>
public sealed record SlotOption(string SlotId, string HospitalName, DateTime StartUtc, DateTime EndUtc,
    SlotAvailability Availability = SlotAvailability.Available);

public sealed record DoctorSlots(BookableDoctor Doctor, IReadOnlyList<SlotOption> Slots);

/// <summary>
/// F2 – Online Appointment Booking. Owns every booking rule; controllers only translate results.
/// Patients act for themselves; Receptionists act for a patient they choose.
/// </summary>
public interface IAppointmentService
{
    /// <summary>Receptionist only: active patients whose name or email contains the query.</summary>
    Task<AppointmentResult<IReadOnlyList<User>>> SearchPatientsAsync(RecordActor actor, string? query);

    /// <summary>The patient the actor is booking for: themselves (Patient) or the chosen patient (Receptionist).</summary>
    Task<AppointmentResult<User>> GetPatientForBookingAsync(RecordActor actor, string? patientId);

    Task<AppointmentResult<IReadOnlyList<BookableDoctor>>> GetBookableDoctorsAsync(RecordActor actor);

    /// <summary>
    /// The doctor's slots from now until the end of the booking window: open ones can be chosen, booked and held
    /// ones are listed as unavailable, removed (Blocked) ones are left out. A slot booked by the patient is marked as theirs.
    /// </summary>
    Task<AppointmentResult<DoctorSlots>> GetSlotsAsync(RecordActor actor, string doctorId, string? patientId);

    Task<AppointmentResult<Appointment>> BookAsync(RecordActor actor, string slotId, string? patientId);

    /// <summary>Returns an appointment only when the patient owns it or the actor is a receptionist.</summary>
    Task<AppointmentResult<Appointment>> GetAppointmentForChangeAsync(RecordActor actor, string appointmentId);
    Task<AppointmentResult<Appointment>> CancelAsync(RecordActor actor, string appointmentId);
    Task<AppointmentResult<Appointment>> RescheduleAsync(RecordActor actor, string appointmentId, string replacementSlotId);
    /// <summary>F7: patient rescheduling after doctor-reported leave; bypasses only F3's 2-hour cutoff.</summary>
    Task<AppointmentResult<Appointment>> RescheduleForDoctorLeaveAsync(RecordActor actor, string appointmentId, string replacementSlotId);

    /// <summary>All appointments of the patient (Patient: their own; Receptionist: the chosen patient).</summary>
    Task<AppointmentResult<IReadOnlyList<Appointment>>> GetPatientAppointmentsAsync(RecordActor actor, string? patientId);

    /// <summary>Doctor only: their appointments from the start of today (Dhaka) through the booking window.</summary>
    Task<AppointmentResult<IReadOnlyList<Appointment>>> GetDoctorScheduleAsync(RecordActor actor);
}
