using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

/// <summary>F15 – MongoDB queries for the pharmacist-to-pharmacy link.</summary>
public class PharmacistProfileRepository : IPharmacistProfileRepository
{
    private readonly IMongoCollection<PharmacistProfile> _profiles;

    public PharmacistProfileRepository(MongoDbContext context) => _profiles = context.PharmacistProfiles;

    public async Task<PharmacistProfile?> GetByUserIdAsync(string userId) =>
        await _profiles.Find(p => p.Id == userId).FirstOrDefaultAsync();

    public Task<List<PharmacistProfile>> GetByPharmacyAsync(string pharmacyId) =>
        _profiles.Find(p => p.PharmacyId == pharmacyId).ToListAsync();

    public Task AssignAsync(string userId, string pharmacyId, DateTime nowUtc) =>
        _profiles.UpdateOneAsync(
            p => p.Id == userId,
            Builders<PharmacistProfile>.Update
                .Set(p => p.PharmacyId, pharmacyId)
                .Set(p => p.UpdatedAt, nowUtc)
                .SetOnInsert(p => p.CreatedAt, nowUtc),
            new UpdateOptions { IsUpsert = true });
}
