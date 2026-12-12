using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

/// <summary>MongoDB queries for doctor-specific profile data.</summary>
public sealed class DoctorProfileRepository : IDoctorProfileRepository
{
    private readonly IMongoCollection<DoctorProfile> _profiles;

    public DoctorProfileRepository(MongoDbContext context) => _profiles = context.DoctorProfiles;

    public async Task<DoctorProfile?> GetByUserIdAsync(string userId) =>
        await _profiles.Find(p => p.Id == userId).FirstOrDefaultAsync().ConfigureAwait(false);

    public async Task<DoctorProfile?> GetByLicenceNumberAsync(string licenceNumber) =>
        await _profiles.Find(p => p.LicenceNumber == licenceNumber.Trim()).FirstOrDefaultAsync().ConfigureAwait(false);

    public Task<List<DoctorProfile>> GetByDepartmentAsync(
        string departmentId, DoctorVerificationStatus? status = null)
    {
        var filter = Builders<DoctorProfile>.Filter.Eq(p => p.DepartmentId, departmentId);
        if (status.HasValue)
            filter &= Builders<DoctorProfile>.Filter.Eq(p => p.VerificationStatus, status.Value);

        return _profiles.Find(filter).SortBy(p => p.Specialty).ToListAsync();
    }

    public Task<List<DoctorProfile>> GetByVerificationStatusAsync(DoctorVerificationStatus status) =>
        _profiles.Find(p => p.VerificationStatus == status).ToListAsync();

    public Task CreateAsync(DoctorProfile profile) => _profiles.InsertOneAsync(profile);

    public Task ReplaceAsync(DoctorProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.Id))
            throw new ArgumentException("A doctor user ID is required for replacement.", nameof(profile));

        return _profiles.ReplaceOneAsync(p => p.Id == profile.Id, profile);
    }
}
