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

    public Task<List<DoctorProfile>> GetAllAsync() =>
        _profiles.Find(FilterDefinition<DoctorProfile>.Empty).SortBy(p => p.Specialty).ToListAsync();

    public Task<List<DoctorProfile>> GetExpiredApprovedAsync(DateTime todayUtc) =>
        _profiles.Find(p => p.VerificationStatus == DoctorVerificationStatus.Approved &&
            p.LicenceExpiryDate != null && p.LicenceExpiryDate < todayUtc).ToListAsync();

    public async Task<bool> TryUpdateVerificationAsync(string userId, DoctorVerificationStatus expectedStatus,
        DoctorVerificationStatus newStatus, string? reason, string? reviewedByUserId, DateTime nowUtc)
    {
        var update = Builders<DoctorProfile>.Update
            .Set(p => p.VerificationStatus, newStatus)
            .Set(p => p.VerificationReason, string.IsNullOrWhiteSpace(reason) ? null : reason.Trim())
            .Set(p => p.VerifiedByUserId, reviewedByUserId)
            .Set(p => p.VerifiedAt, nowUtc)
            .Set(p => p.UpdatedAt, nowUtc);
        var result = await _profiles.UpdateOneAsync(
            p => p.Id == userId && p.VerificationStatus == expectedStatus, update).ConfigureAwait(false);
        return result.ModifiedCount == 1;
    }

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

    /// <summary>F4: compares specialties ignoring case ("cardiology" finds "Cardiology") without a regular expression.</summary>
    private static readonly Collation IgnoreCase = new("en", strength: CollationStrength.Secondary);

    public Task<List<DoctorProfile>> SearchApprovedAsync(string? specialty, decimal? maxFee)
    {
        var filter = Builders<DoctorProfile>.Filter.Eq(p => p.VerificationStatus, DoctorVerificationStatus.Approved);
        if (!string.IsNullOrWhiteSpace(specialty))
            filter &= Builders<DoctorProfile>.Filter.Eq(p => p.Specialty, specialty.Trim());
        if (maxFee.HasValue)
            filter &= Builders<DoctorProfile>.Filter.Lte(p => p.ConsultationFee, maxFee.Value);

        return _profiles.Find(filter, new FindOptions { Collation = IgnoreCase }).ToListAsync();
    }

    public async Task<List<string>> GetApprovedSpecialtiesAsync()
    {
        using var cursor = await _profiles.DistinctAsync(p => p.Specialty,
            p => p.VerificationStatus == DoctorVerificationStatus.Approved).ConfigureAwait(false);
        return await cursor.ToListAsync().ConfigureAwait(false);
    }

    public Task CreateAsync(DoctorProfile profile) => _profiles.InsertOneAsync(profile);

    public Task ReplaceAsync(DoctorProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.Id))
            throw new ArgumentException("A doctor user ID is required for replacement.", nameof(profile));

        return _profiles.ReplaceOneAsync(p => p.Id == profile.Id, profile);
    }
}
