using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

/// <summary>MongoDB queries for patient-specific profile data.</summary>
public sealed class PatientProfileRepository : IPatientProfileRepository
{
    private readonly IMongoCollection<PatientProfile> _profiles;

    public PatientProfileRepository(MongoDbContext context) => _profiles = context.PatientProfiles;

    public async Task<PatientProfile?> GetByUserIdAsync(string userId) =>
        await _profiles.Find(p => p.Id == userId).FirstOrDefaultAsync().ConfigureAwait(false);

    public Task CreateAsync(PatientProfile profile) => _profiles.InsertOneAsync(profile);

    public Task ReplaceAsync(PatientProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.Id))
            throw new ArgumentException("A patient user ID is required for replacement.", nameof(profile));

        return _profiles.ReplaceOneAsync(p => p.Id == profile.Id, profile);
    }
}
