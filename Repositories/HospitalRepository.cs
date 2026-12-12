using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

/// <summary>MongoDB queries for the hospital directory.</summary>
public sealed class HospitalRepository : IHospitalRepository
{
    private readonly IMongoCollection<Hospital> _hospitals;

    public HospitalRepository(MongoDbContext context) => _hospitals = context.Hospitals;

    public async Task<Hospital?> GetByIdAsync(string id) =>
        await _hospitals.Find(h => h.Id == id).FirstOrDefaultAsync().ConfigureAwait(false);

    public async Task<Hospital?> GetByNameAsync(string name) =>
        await _hospitals.Find(h => h.Name == name.Trim()).FirstOrDefaultAsync().ConfigureAwait(false);

    public Task<List<Hospital>> GetActiveAsync() =>
        _hospitals.Find(h => h.IsActive).SortBy(h => h.Name).ToListAsync();

    public Task CreateAsync(Hospital hospital) => _hospitals.InsertOneAsync(hospital);

    public Task ReplaceAsync(Hospital hospital)
    {
        if (string.IsNullOrWhiteSpace(hospital.Id))
            throw new ArgumentException("A hospital ID is required for replacement.", nameof(hospital));

        return _hospitals.ReplaceOneAsync(h => h.Id == hospital.Id, hospital);
    }
}
