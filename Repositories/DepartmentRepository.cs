using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

/// <summary>MongoDB queries for hospital departments.</summary>
public sealed class DepartmentRepository : IDepartmentRepository
{
    private readonly IMongoCollection<Department> _departments;

    public DepartmentRepository(MongoDbContext context) => _departments = context.Departments;

    public async Task<Department?> GetByIdAsync(string id) =>
        await _departments.Find(d => d.Id == id).FirstOrDefaultAsync().ConfigureAwait(false);

    public async Task<Department?> GetByCodeAsync(string hospitalId, string code) =>
        await _departments.Find(d => d.HospitalId == hospitalId && d.Code == code.Trim().ToUpperInvariant())
            .FirstOrDefaultAsync().ConfigureAwait(false);

    public Task<List<Department>> GetByHospitalAsync(string hospitalId, bool activeOnly = true)
    {
        var filter = Builders<Department>.Filter.Eq(d => d.HospitalId, hospitalId);
        if (activeOnly)
            filter &= Builders<Department>.Filter.Eq(d => d.IsActive, true);

        return _departments.Find(filter).SortBy(d => d.Name).ToListAsync();
    }

    public Task CreateAsync(Department department) => _departments.InsertOneAsync(department);

    public Task ReplaceAsync(Department department)
    {
        if (string.IsNullOrWhiteSpace(department.Id))
            throw new ArgumentException("A department ID is required for replacement.", nameof(department));

        return _departments.ReplaceOneAsync(d => d.Id == department.Id, department);
    }
}
