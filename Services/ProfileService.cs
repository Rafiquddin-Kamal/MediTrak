using MediTrack.Web.Models;
using MediTrack.Web.Repositories;

namespace MediTrack.Web.Services;

/// <summary>Enforces account-role and profile rules without exposing MongoDB to controllers.</summary>
public sealed class ProfileService : IProfileService
{
    private readonly IUserRepository _users;
    private readonly IPatientProfileRepository _patients;
    private readonly IDoctorProfileRepository _doctors;
    private readonly TimeProvider _clock;

    public ProfileService(
        IUserRepository users,
        IPatientProfileRepository patients,
        IDoctorProfileRepository doctors,
        TimeProvider clock)
    {
        _users = users;
        _patients = patients;
        _doctors = doctors;
        _clock = clock;
    }

    public async Task<PatientProfile> EnsurePatientProfileAsync(string patientUserId)
    {
        if (string.IsNullOrWhiteSpace(patientUserId))
            throw new ArgumentException("A patient user ID is required.", nameof(patientUserId));

        var user = await _users.GetByIdAsync(patientUserId);
        if (user is null || user.Role != Role.Patient)
            throw new InvalidOperationException("The account is not an existing patient account.");

        var existing = await _patients.GetByUserIdAsync(patientUserId);
        if (existing is not null) return existing;

        var profile = new PatientProfile
        {
            Id = patientUserId,
            CreatedAt = _clock.GetUtcNow().UtcDateTime
        };
        await _patients.CreateAsync(profile);
        return profile;
    }

    public Task<PatientProfile?> GetPatientProfileAsync(string patientUserId) =>
        _patients.GetByUserIdAsync(patientUserId);

    public async Task<bool> UpdatePatientProfileAsync(
        string patientUserId, string name, string? phone, DateTime? dateOfBirth, string? address)
    {
        if (string.IsNullOrWhiteSpace(patientUserId) || string.IsNullOrWhiteSpace(name)) return false;
        var user = await _users.GetByIdAsync(patientUserId);
        if (user is null || user.Role != Role.Patient || !user.IsActive) return false;
        if (dateOfBirth.HasValue && dateOfBirth.Value.Date > _clock.GetUtcNow().UtcDateTime.Date) return false;

        var profile = await _patients.GetByUserIdAsync(patientUserId);
        if (profile is null) return false;

        if (!await _users.UpdateNameAsync(patientUserId, name.Trim())) return false;
        profile.Phone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim();
        profile.DateOfBirth = dateOfBirth.HasValue
            ? DateTime.SpecifyKind(dateOfBirth.Value.Date, DateTimeKind.Utc)
            : null;
        profile.Address = string.IsNullOrWhiteSpace(address) ? null : address.Trim();
        profile.UpdatedAt = _clock.GetUtcNow().UtcDateTime;
        await _patients.ReplaceAsync(profile);
        return true;
    }

    public Task<DoctorProfile?> GetDoctorProfileAsync(string doctorUserId) =>
        _doctors.GetByUserIdAsync(doctorUserId);

    public async Task<DoctorProfile?> CreateDoctorProfileAsync(DoctorProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (string.IsNullOrWhiteSpace(profile.Id) || string.IsNullOrWhiteSpace(profile.LicenceNumber))
            return null;

        var user = await _users.GetByIdAsync(profile.Id);
        if (user is null || user.Role != Role.Doctor ||
            await _doctors.GetByUserIdAsync(profile.Id) is not null ||
            await _doctors.GetByLicenceNumberAsync(profile.LicenceNumber) is not null)
            return null;

        var now = _clock.GetUtcNow().UtcDateTime;
        profile.LicenceNumber = profile.LicenceNumber.Trim();
        profile.CreatedAt = now;
        profile.UpdatedAt = null;
        await _doctors.CreateAsync(profile);
        return profile;
    }

    public async Task<bool> UpdateDoctorProfileAsync(DoctorProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (string.IsNullOrWhiteSpace(profile.Id) || string.IsNullOrWhiteSpace(profile.LicenceNumber))
            return false;

        var user = await _users.GetByIdAsync(profile.Id);
        if (user is null || user.Role != Role.Doctor) return false;

        var licenceOwner = await _doctors.GetByLicenceNumberAsync(profile.LicenceNumber);
        if (licenceOwner is not null && licenceOwner.Id != profile.Id) return false;
        if (await _doctors.GetByUserIdAsync(profile.Id) is null) return false;

        profile.LicenceNumber = profile.LicenceNumber.Trim();
        profile.UpdatedAt = _clock.GetUtcNow().UtcDateTime;
        await _doctors.ReplaceAsync(profile);
        return true;
    }
}
