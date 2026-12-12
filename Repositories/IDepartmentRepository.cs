using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public interface IDepartmentRepository
{
    Task<Department?> GetByIdAsync(string id);
    Task<Department?> GetByCodeAsync(string hospitalId, string code);
    Task<List<Department>> GetByHospitalAsync(string hospitalId, bool activeOnly = true);
    Task CreateAsync(Department department);
    Task ReplaceAsync(Department department);
}
