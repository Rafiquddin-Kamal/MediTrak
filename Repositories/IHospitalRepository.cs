using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public interface IHospitalRepository
{
    Task<Hospital?> GetByIdAsync(string id);
    Task<Hospital?> GetByNameAsync(string name);
    Task<List<Hospital>> GetActiveAsync();
    Task CreateAsync(Hospital hospital);
    Task ReplaceAsync(Hospital hospital);
}
