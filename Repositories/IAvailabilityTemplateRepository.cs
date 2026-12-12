using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public interface IAvailabilityTemplateRepository
{
    Task<AvailabilityTemplate?> GetByIdAsync(string id);
    Task<List<AvailabilityTemplate>> GetByDoctorAsync(string doctorId, bool activeOnly = false);
    Task<List<AvailabilityTemplate>> GetActiveByDoctorAsync(string doctorId);
    Task CreateAsync(AvailabilityTemplate template);
    Task ReplaceAsync(AvailabilityTemplate template);
}
