using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public interface ISlotRepository
{
    Task<List<Slot>> GetOverlappingAsync(string doctorId, DateTime fromUtc, DateTime toUtc);
    Task<int> InsertIfAbsentAsync(IReadOnlyCollection<Slot> slots);

    Task<Slot?> GetByIdAsync(string slotId);

    /// <summary>F2: the doctor's Open slots that start after <paramref name="fromUtc"/> and before <paramref name="toUtc"/>, earliest first.</summary>
    Task<List<Slot>> GetOpenForDoctorAsync(string doctorId, DateTime fromUtc, DateTime toUtc);

    /// <summary>F2: the doctor's Open, Held and Booked slots starting after <paramref name="fromUtc"/> and before <paramref name="toUtc"/> (Blocked ones are left out).</summary>
    Task<List<Slot>> GetVisibleForDoctorAsync(string doctorId, DateTime fromUtc, DateTime toUtc);

    /// <summary>Slots generated from the template that start after <paramref name="afterUtc"/>, any status.</summary>
    Task<List<Slot>> GetFromTemplateAsync(string templateId, DateTime afterUtc);

    /// <summary>Open or Held slots of the doctor starting in (fromUtc, toUtc) become Blocked. Booked slots are not touched. Returns the count.</summary>
    Task<long> BlockUnbookedAsync(string doctorId, DateTime fromUtc, DateTime toUtc);

    /// <summary>Deletes the template's slots starting after <paramref name="afterUtc"/> that are not Booked. Returns the count.</summary>
    Task<long> DeleteUnbookedFromTemplateAsync(string templateId, DateTime afterUtc);
}
