using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Repositories;

namespace MediTrack.Web.Services;

/// <summary>F6: admin review and automatic suspension of expired medical licences.</summary>
public sealed class DoctorCredentialVerificationService : IDoctorCredentialVerificationService
{
    private readonly IDoctorProfileRepository _profiles;
    private readonly IUserRepository _users;
    private readonly IAppointmentRepository _appointments;
    private readonly INotificationService _notifications;
    private readonly TimeProvider _clock;
    private readonly ILogger<DoctorCredentialVerificationService> _logger;

    public DoctorCredentialVerificationService(IDoctorProfileRepository profiles, IUserRepository users,
        IAppointmentRepository appointments, INotificationService notifications, TimeProvider clock,
        ILogger<DoctorCredentialVerificationService> logger)
    {
        _profiles = profiles; _users = users; _appointments = appointments; _notifications = notifications;
        _clock = clock; _logger = logger;
    }

    public async Task<IReadOnlyList<DoctorVerificationListItemViewModel>> GetDoctorsAsync()
    {
        var profiles = await _profiles.GetAllAsync();
        var items = new List<DoctorVerificationListItemViewModel>(profiles.Count);
        foreach (var profile in profiles)
        {
            var user = string.IsNullOrWhiteSpace(profile.Id) ? null : await _users.GetByIdAsync(profile.Id);
            items.Add(new DoctorVerificationListItemViewModel
            {
                DoctorId = profile.Id ?? string.Empty, DoctorName = user?.Name ?? "Unknown doctor",
                Email = user?.Email ?? string.Empty, Specialty = profile.Specialty, LicenceNumber = profile.LicenceNumber,
                LicenceExpiryDate = profile.LicenceExpiryDate, Status = profile.VerificationStatus, Reason = profile.VerificationReason
            });
        }
        return items;
    }

    public async Task<bool> ReviewAsync(string doctorId, DoctorVerificationStatus decision, string? reason, string adminUserId)
    {
        if (!Enum.IsDefined(decision) || decision == DoctorVerificationStatus.Pending)
            throw new ArgumentException("Choose Approved, Rejected or Suspended.", nameof(decision));
        if ((decision == DoctorVerificationStatus.Rejected || decision == DoctorVerificationStatus.Suspended) && string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("A reason is required when rejecting or suspending a doctor.", nameof(reason));
        var profile = await _profiles.GetByUserIdAsync(doctorId);
        if (profile is null) return false;
        var allowed = profile.VerificationStatus == DoctorVerificationStatus.Pending ||
            (profile.VerificationStatus == DoctorVerificationStatus.Approved && decision == DoctorVerificationStatus.Suspended);
        if (!allowed) throw new InvalidOperationException("This doctor's current verification status cannot be changed to the selected decision.");
        if (decision == DoctorVerificationStatus.Approved &&
            (profile.LicenceExpiryDate is not DateTime expiry || expiry.Date < _clock.GetUtcNow().UtcDateTime.Date))
            throw new InvalidOperationException("A valid medical licence expiry date is required before approval.");
        return await _profiles.TryUpdateVerificationAsync(doctorId, profile.VerificationStatus, decision, reason, adminUserId,
            _clock.GetUtcNow().UtcDateTime);
    }

    public async Task<int> ProcessExpiredLicencesAsync(CancellationToken cancellationToken = default)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var expired = await _profiles.GetExpiredApprovedAsync(now.Date);
        var suspended = 0;
        foreach (var profile in expired)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(profile.Id)) continue;
            const string reason = "Medical licence expired. Upcoming appointments require clinic review.";
            var changed = await _profiles.TryUpdateVerificationAsync(profile.Id, DoctorVerificationStatus.Approved,
                DoctorVerificationStatus.Suspended, reason, null, now);
            if (!changed) continue;
            suspended++;
            var affected = await _appointments.FlagUpcomingForDoctorAsync(profile.Id, now, reason, now);
            foreach (var appointment in affected)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    await _notifications.SendAsync(appointment.PatientId, NotificationCategory.Appointment,
                        "Appointment requires clinic review",
                        $"Your appointment with {appointment.DoctorName} may need to be rescheduled because the doctor's medical licence has expired. Please contact the clinic.",
                        "/Appointment/Mine");
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not notify patient {PatientId} about credential issue for appointment {AppointmentId}.", appointment.PatientId, appointment.Id);
                }
            }
        }
        return suspended;
    }
}
