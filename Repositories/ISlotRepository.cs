using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public interface ISlotRepository
{
    Task<List<Slot>> GetOverlappingAsync(string doctorId, DateTime fromUtc, DateTime toUtc);
    Task<int> InsertIfAbsentAsync(IReadOnlyCollection<Slot> slots);
}
