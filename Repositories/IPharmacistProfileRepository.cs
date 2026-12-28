using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public interface IPharmacistProfileRepository
{
    /// <summary>Null if the pharmacist has not been assigned to a pharmacy yet.</summary>
    Task<PharmacistProfile?> GetByUserIdAsync(string userId);

    /// <summary>Everyone assigned to the pharmacy, for its low-stock notifications.</summary>
    Task<List<PharmacistProfile>> GetByPharmacyAsync(string pharmacyId);

    /// <summary>Assigns the pharmacist to a pharmacy, replacing any earlier assignment.</summary>
    Task AssignAsync(string userId, string pharmacyId, DateTime nowUtc);
}
