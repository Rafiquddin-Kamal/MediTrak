using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

/// <summary>MongoDB queries for the pharmacy directory.</summary>
public sealed class PharmacyRepository : IPharmacyRepository
{
    private readonly IMongoCollection<Pharmacy> _pharmacies;

    public PharmacyRepository(MongoDbContext context) => _pharmacies = context.Pharmacies;

    public async Task<Pharmacy?> GetByIdAsync(string id) =>
        await _pharmacies.Find(p => p.Id == id).FirstOrDefaultAsync().ConfigureAwait(false);

    public async Task<Pharmacy?> GetByNameAsync(string name) =>
        await _pharmacies.Find(p => p.Name == name.Trim()).FirstOrDefaultAsync().ConfigureAwait(false);

    public Task<List<Pharmacy>> GetActiveAsync() =>
        _pharmacies.Find(p => p.IsActive).SortBy(p => p.Name).ToListAsync();

    public Task CreateAsync(Pharmacy pharmacy) => _pharmacies.InsertOneAsync(pharmacy);

    public Task ReplaceAsync(Pharmacy pharmacy)
    {
        if (string.IsNullOrWhiteSpace(pharmacy.Id))
            throw new ArgumentException("A pharmacy ID is required for replacement.", nameof(pharmacy));

        return _pharmacies.ReplaceOneAsync(p => p.Id == pharmacy.Id, pharmacy);
    }
}
