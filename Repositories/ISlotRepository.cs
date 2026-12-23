using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public interface ISlotRepository
{
    Task<List<Slot>> GetOverlappingAsync(string doctorId, DateTime fromUtc, DateTime toUtc);
    Task<int> InsertIfAbsentAsync(IReadOnlyCollection<Slot> slots);

    Task<Slot?> GetByIdAsync(string slotId);

    /// <summary>F2: the doctor's Open slots that start after <paramref name="fromUtc"/> and before <paramref name="toUtc"/>, earliest first.</summary>
    Task<List<Slot>> GetOpenForDoctorAsync(string doctorId, DateTime fromUtc, DateTime toUtc);

    /// <summary>
    /// F4: for each of <paramref name="doctorIds"/>, its earliest Open slot starting after <paramref name="fromUtc"/> and
    /// before <paramref name="toUtc"/>, optionally only at <paramref name="hospitalId"/>. Doctors with no such slot are
    /// left out. One slot per doctor, in no particular order (the service ranks them).
    /// </summary>
    Task<List<Slot>> GetEarliestOpenPerDoctorAsync(IReadOnlyCollection<string> doctorIds, string? hospitalId, DateTime fromUtc, DateTime toUtc);

    /// <summary>F2: the doctor's Open, Held and Booked slots starting after <paramref name="fromUtc"/> and before <paramref name="toUtc"/> (Blocked ones are left out).</summary>
    Task<List<Slot>> GetVisibleForDoctorAsync(string doctorId, DateTime fromUtc, DateTime toUtc);

    /// <summary>Slots generated from the template that start after <paramref name="afterUtc"/>, any status.</summary>
    Task<List<Slot>> GetFromTemplateAsync(string templateId, DateTime afterUtc);

    /// <summary>Open or Held slots of the doctor starting in (fromUtc, toUtc) become Blocked. Booked slots are not touched. Returns the count.</summary>
    Task<long> BlockUnbookedAsync(string doctorId, DateTime fromUtc, DateTime toUtc);

    /// <summary>F7: blocks open/held slots whose interval overlaps a leave period.</summary>
    Task<long> BlockUnbookedOverlappingAsync(string doctorId, DateTime fromUtc, DateTime toUtc, DateTime nowUtc);

    /// <summary>Deletes the template's slots starting after <paramref name="afterUtc"/> that are not Booked. Returns the count.</summary>
    Task<long> DeleteUnbookedFromTemplateAsync(string templateId, DateTime afterUtc);

    /// <summary>F5: Held slots whose hold ended at or before <paramref name="nowUtc"/>.</summary>
    Task<List<Slot>> GetLapsedHoldsAsync(DateTime nowUtc);

    /// <summary>F5: ends a hold early (the offer was declined). The slot stays Held until it is offered again or reopened.</summary>
    Task<bool> EndHoldAsync(string slotId, DateTime expectedHeldUntil, DateTime nowUtc);

    /// <summary>F5: Held → Open, only if the hold still ends at <paramref name="expectedHeldUntil"/> (nobody re-offered it).</summary>
    Task<bool> ReopenHeldAsync(string slotId, DateTime expectedHeldUntil);
}
