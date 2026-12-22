using MediTrack.Web.Models;

namespace MediTrack.Web.Services;

/// <summary>One of the patient's waitlist entries. Position is 1-based and only set while Waiting.</summary>
public sealed record WaitlistItem(WaitlistEntry Entry, int? Position, bool CanAccept);

/// <summary>F5 – Waitlist &amp; Auto Slot Allocation. Owns every waitlist rule.</summary>
public interface IWaitlistService
{
    /// <summary>Patient only: waits for any freed slot of the doctor on one Asia/Dhaka day ("yyyy-MM-dd").</summary>
    Task<AppointmentResult<WaitlistEntry>> JoinAsync(RecordActor actor, string doctorId, string clinicDate);

    Task<AppointmentResult<IReadOnlyList<WaitlistItem>>> GetMineAsync(RecordActor actor);

    /// <summary>Books the held slot. Decides itself whether the 15 minutes are over; it never relies on the worker.</summary>
    Task<AppointmentResult<Appointment>> AcceptAsync(RecordActor actor, string entryId);

    /// <summary>Declines the current offer (which passes to the next patient), or leaves the line.</summary>
    Task<AppointmentResult<WaitlistEntry>> LeaveAsync(RecordActor actor, string entryId);

    /// <summary>Offers a freed slot to the first eligible patient, or reopens it. Never throws: the freeing change is already saved.</summary>
    Task AllocateFreedSlotAsync(string slotId);

    /// <summary>The doctor removed a whole day: everyone waiting for it is told. Never throws.</summary>
    Task CloseDayAsync(string doctorId, string clinicDate, string reason);

    /// <summary>The doctor's slots were removed: patients who were offered one return to their place in line. Never throws.</summary>
    Task ReturnRemovedOffersAsync(string? doctorId);

    /// <summary>One worker pass: passes lapsed holds on, repairs offers of removed slots, closes past days. Safe to run twice.</summary>
    Task<int> ProcessHoldsAsync(CancellationToken cancellationToken = default);
}
