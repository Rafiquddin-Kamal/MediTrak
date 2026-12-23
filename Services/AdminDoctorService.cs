using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Repositories;

namespace MediTrack.Web.Services;

public sealed class AdminDoctorService : IAdminDoctorService
{
    private readonly IAuthService _auth;
    private readonly IDoctorProfileRepository _profiles;
    private readonly TimeProvider _clock;

    public AdminDoctorService(IAuthService auth, IDoctorProfileRepository profiles, TimeProvider clock)
    {
        _auth = auth;
        _profiles = profiles;
        _clock = clock;
    }

    public async Task CreateDoctorAsync(AdminDoctorCreateViewModel model)
    {
        if (await _auth.EmailExistsAsync(model.Email))
            throw new InvalidOperationException("An account with this email already exists.");

        if (await _profiles.GetByLicenceNumberAsync(model.LicenceNumber.Trim()) is not null)
            throw new InvalidOperationException("A doctor with this medical licence number already exists.");
        if (model.LicenceExpiryDate is null || model.LicenceExpiryDate.Value.Date < _clock.GetUtcNow().UtcDateTime.Date)
            throw new InvalidOperationException("Enter a valid medical licence expiry date that is today or later.");

        var user = await _auth.CreateUserAsync(
            model.Name, model.Email, model.Password, Role.Doctor);

        var now = _clock.GetUtcNow().UtcDateTime;
        var profile = new DoctorProfile
        {
            Id = user.Id,
            Specialty = model.Specialty.Trim(),
            LicenceNumber = model.LicenceNumber.Trim(),
            ConsultationFee = model.ConsultationFee,
            VerificationStatus = DoctorVerificationStatus.Pending,
            LicenceExpiryDate = model.LicenceExpiryDate?.Date,
            RatingAverage = 0,
            RatingCount = 0,
            CreatedAt = now
        };

        await _profiles.CreateAsync(profile);
    }
}
