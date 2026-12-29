using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

/// <summary>What happened when the booking transaction ran.</summary>
public enum BookingWriteResult
{
    Booked,
    /// <summary>The slot was no longer Open (or had started) when the transaction tried to reserve it.</summary>
    SlotTaken,
    /// <summary>The unique partial index refused a second active booking for this patient, doctor and day.</summary>
    DuplicateDay,
    /// <summary>The MongoDB server is standalone; transactions need a replica set (Atlas always is one).</summary>
    TransactionsUnsupported
}

/// <summary>What happens to the slot of an appointment the doctor cancels.</summary>
public enum SlotRelease
{
    /// <summary>The slot stays but becomes Blocked (the doctor removed that day), so it is never offered or regenerated.</summary>
    Block,
    /// <summary>The slot is deleted (the doctor removed the weekly schedule it came from).</summary>
    Delete,
    /// <summary>The slot can be used by another patient: Open, or Held for the F5 waitlist if someone is waiting for that doctor and day.</summary>
    Open
}

public enum RescheduleWriteResult
{
    Rescheduled,
    SlotTaken,
    AlreadyInactive,
    RescheduleLimitReached,
    DuplicateDay,
    TransactionsUnsupported
}

public enum CancelWriteResult
{
    Cancelled,
    /// <summary>The appointment was already inactive (cancelled, completed...), so nothing changed.</summary>
    AlreadyInactive,
    TransactionsUnsupported
}

public interface IAppointmentRepository
{
    Task<Appointment?> GetByIdAsync(string id);

    Task<List<Appointment>> GetByIdsAsync(IEnumerable<string> ids);

    /// <summary>F14: active appointments still Booked (not confirmed) that start after <paramref name="afterUtc"/> and no later than <paramref name="untilUtc"/>.</summary>
    Task<List<Appointment>> GetUnconfirmedStartingAsync(DateTime afterUtc, DateTime untilUtc);

    /// <summary>Conditionally changes one appointment status; expectedStatus prevents stale or illegal transitions.</summary>
    Task<bool> TryTransitionStatusAsync(string appointmentId, AppointmentStatus expectedStatus, AppointmentStatus newStatus, bool isActive, DateTime nowUtc);

    /// <summary>Marks eligible Booked/Confirmed appointments as NoShow after the configured grace period.</summary>
    Task<List<Appointment>> MarkOverdueNoShowsAsync(DateTime cutoffUtc, DateTime nowUtc);

    /// <summary>All of the patient's appointments, earliest first.</summary>
    Task<List<Appointment>> GetForPatientAsync(string patientId);

    /// <summary>The doctor's appointments starting in [fromUtc, toUtc), earliest first.</summary>
    Task<List<Appointment>> GetForDoctorAsync(string doctorId, DateTime fromUtc, DateTime toUtc);

    /// <summary>The doctor's active appointments starting after <paramref name="fromUtc"/> and before <paramref name="toUtc"/>.</summary>
    Task<List<Appointment>> GetActiveForDoctorAsync(string doctorId, DateTime fromUtc, DateTime toUtc);

    /// <summary>F7: active appointments whose interval overlaps a leave period.</summary>
    Task<List<Appointment>> GetActiveOverlappingForDoctorAsync(string doctorId, DateTime fromUtc, DateTime toUtc, DateTime nowUtc);

    Task<List<Appointment>> GetActiveBySlotIdsAsync(IEnumerable<string> slotIds);

    /// <summary>Flags future active appointments after a doctor's licence expires.</summary>
    Task<List<Appointment>> FlagUpcomingForDoctorAsync(string doctorId, DateTime fromUtc, string reason, DateTime nowUtc);

    /// <summary>
    /// In one transaction: marks the appointment Cancelled (only if it is still active) with the reason,
    /// and blocks, deletes or reopens its slot. Either both change or neither.
    /// With <paramref name="onlyIfUnconfirmed"/> (F14) nothing changes if the patient confirmed or moved it meanwhile.
    /// </summary>
    Task<CancelWriteResult> CancelAndReleaseSlotAsync(Appointment appointment, string reason, SlotRelease release, DateTime nowUtc, bool enforcePatientChangeCutoff = false, bool recordLateCancellationStrike = false, bool onlyIfUnconfirmed = false);

    /// <summary>Atomically reserves the replacement slot, updates the appointment (with the status it carries), and releases its old slot (Open, or Held for the F5 waitlist).</summary>
    Task<RescheduleWriteResult> RescheduleAsync(Appointment appointment, Slot replacement, DateTime nowUtc, bool blockOriginalSlot = false);

    /// <summary>F12: true if the patient has or had an appointment with the doctor that was not cancelled or missed.</summary>
    Task<bool> HasWithDoctorAsync(string patientId, string doctorId);

    Task<bool> HasActiveOnDayAsync(string patientId, string doctorId, string clinicDate);

    /// <summary>True if the patient already has an active appointment (with any doctor) overlapping [startUtc, endUtc).</summary>
    Task<bool> HasActiveOverlapAsync(string patientId, DateTime startUtc, DateTime endUtc);

    /// <summary>
    /// In one transaction: changes the slot Open → Booked (only if it is still Open and starts after
    /// <paramref name="nowUtc"/>) and inserts <paramref name="appointment"/>. Either both are saved or neither.
    /// </summary>
    Task<BookingWriteResult> BookAsync(Appointment appointment, DateTime nowUtc);
}
