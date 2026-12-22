using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public enum WaitlistOfferResult
{
    Offered,
    /// <summary>The entry is no longer Waiting: try the next patient.</summary>
    EntryUnavailable,
    /// <summary>The slot is no longer held as expected (another worker offered it, or it was removed).</summary>
    SlotUnavailable,
    TransactionsUnsupported
}

/// <summary>F5 – waitlist queries. Every status change is conditional on the expected status, so it is safe to repeat.</summary>
public interface IWaitlistRepository
{
    /// <summary>False if the patient already has an active entry for this doctor and day (unique index).</summary>
    Task<bool> AddAsync(WaitlistEntry entry);
    Task<WaitlistEntry?> GetByIdAsync(string id);

    /// <summary>The patient's entries, newest first.</summary>
    Task<List<WaitlistEntry>> GetForPatientAsync(string patientId, int limit);

    /// <summary>Waiting entries in line order.</summary>
    Task<List<WaitlistEntry>> GetWaitingAsync(string doctorId, string clinicDate);

    /// <summary>Waiting and Offered entries of the day.</summary>
    Task<List<WaitlistEntry>> GetActiveForDayAsync(string doctorId, string clinicDate);

    Task<WaitlistEntry?> GetOfferForSlotAsync(string slotId);

    /// <summary>Entries with an open offer, for one doctor or (null) for all.</summary>
    Task<List<WaitlistEntry>> GetOfferedAsync(string? doctorId);

    /// <summary>
    /// In one transaction: extends the Held slot (only if its hold still ends at <paramref name="slot"/>.HeldUntil) to
    /// <paramref name="expiresAt"/> and changes the entry Waiting → Offered.
    /// </summary>
    Task<WaitlistOfferResult> OfferAsync(string entryId, Slot slot, string hospitalName, DateTime expiresAt, DateTime nowUtc);

    /// <summary>
    /// In one transaction: entry Offered → Accepted and slot Held → Booked (both only while the hold is running), and
    /// inserts the appointment. SlotTaken means the offer is no longer valid.
    /// </summary>
    Task<BookingWriteResult> AcceptAsync(string entryId, Appointment appointment, DateTime nowUtc);

    /// <summary>Ends an active entry (Declined, Expired, Left, Closed) if it still has the expected status and offered slot.</summary>
    Task<bool> TryEndAsync(WaitlistEntry entry, WaitlistStatus newStatus, DateTime nowUtc);

    /// <summary>Offered → Waiting with the original place in line, because the offered slot was removed.</summary>
    Task<bool> ReturnToWaitingAsync(WaitlistEntry entry, DateTime nowUtc);

    /// <summary>Closes Waiting entries for days before <paramref name="clinicDate"/>.</summary>
    Task<long> CloseWaitingBeforeAsync(string clinicDate, DateTime nowUtc);
}
