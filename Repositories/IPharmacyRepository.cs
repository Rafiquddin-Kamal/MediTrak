using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public interface IPharmacyRepository
{
    Task<Pharmacy?> GetByIdAsync(string id);
    Task<Pharmacy?> GetByNameAsync(string name);
    Task<List<Pharmacy>> GetActiveAsync();
    Task CreateAsync(Pharmacy pharmacy);
    Task ReplaceAsync(Pharmacy pharmacy);
}
