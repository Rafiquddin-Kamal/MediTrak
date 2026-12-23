using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace MediTrack.Tests.Services;

public sealed class DoctorCredentialVerificationServiceTests
{
    private readonly IDoctorProfileRepository _profiles = Substitute.For<IDoctorProfileRepository>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IAppointmentRepository _appointments = Substitute.For<IAppointmentRepository>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly FixedClock _clock = new(Sample.Now);
    private readonly DoctorCredentialVerificationService _service;

    public DoctorCredentialVerificationServiceTests() => _service = new(_profiles, _users, _appointments, _notifications, _clock,
        NullLogger<DoctorCredentialVerificationService>.Instance);

    [Theory]
    [InlineData(DoctorVerificationStatus.Approved)]
    [InlineData(DoctorVerificationStatus.Rejected)]
    [InlineData(DoctorVerificationStatus.Suspended)]
    public async Task Admin_decision_updates_a_pending_profile(DoctorVerificationStatus decision)
    {
        _profiles.GetByUserIdAsync(Sample.DoctorId).Returns(new DoctorProfile { Id = Sample.DoctorId, VerificationStatus = DoctorVerificationStatus.Pending, LicenceExpiryDate = Sample.Now.AddYears(1) });
        _profiles.TryUpdateVerificationAsync(Sample.DoctorId, DoctorVerificationStatus.Pending, decision, Arg.Any<string?>(), Sample.OtherPatientId, Sample.Now).Returns(true);
        var result = await _service.ReviewAsync(Sample.DoctorId, decision, decision == DoctorVerificationStatus.Approved ? null : "Review reason", Sample.OtherPatientId);
        Assert.True(result);
    }

    [Fact]
    public async Task Reject_requires_a_reason()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _service.ReviewAsync(Sample.DoctorId, DoctorVerificationStatus.Rejected, " ", Sample.OtherPatientId));
    }

    [Fact]
    public async Task Cannot_approve_without_an_expiry_date()
    {
        _profiles.GetByUserIdAsync(Sample.DoctorId).Returns(new DoctorProfile { Id = Sample.DoctorId, VerificationStatus = DoctorVerificationStatus.Pending });
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ReviewAsync(Sample.DoctorId, DoctorVerificationStatus.Approved, null, Sample.OtherPatientId));
    }

    [Fact]
    public async Task Cannot_approve_expired_licence()
    {
        _profiles.GetByUserIdAsync(Sample.DoctorId).Returns(new DoctorProfile { Id = Sample.DoctorId, VerificationStatus = DoctorVerificationStatus.Pending, LicenceExpiryDate = Sample.Now.AddDays(-1) });
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ReviewAsync(Sample.DoctorId, DoctorVerificationStatus.Approved, null, Sample.OtherPatientId));
    }

    [Fact]
    public async Task Expired_approved_doctor_is_suspended_and_future_bookings_are_flagged_and_notified()
    {
        _profiles.GetExpiredApprovedAsync(Sample.Now.Date).Returns([new DoctorProfile { Id = Sample.DoctorId, VerificationStatus = DoctorVerificationStatus.Approved, LicenceExpiryDate = Sample.Now.Date.AddDays(-1) }]);
        _profiles.TryUpdateVerificationAsync(Sample.DoctorId, DoctorVerificationStatus.Approved, DoctorVerificationStatus.Suspended,
            Arg.Any<string?>(), Arg.Is<string?>(reviewedBy => reviewedBy == null), Sample.Now).Returns(true);
        _appointments.FlagUpcomingForDoctorAsync(Sample.DoctorId, Sample.Now, Arg.Any<string>(), Sample.Now).Returns([new Appointment { Id = "64b0000000000000000000d1", DoctorId = Sample.DoctorId, DoctorName = "Dr One", PatientId = Sample.PatientId }]);
        var count = await _service.ProcessExpiredLicencesAsync();
        Assert.Equal(1, count);
        await _profiles.Received(1).TryUpdateVerificationAsync(Sample.DoctorId, DoctorVerificationStatus.Approved, DoctorVerificationStatus.Suspended,
            Arg.Any<string?>(), Arg.Is<string?>(reviewedBy => reviewedBy == null), Sample.Now);
        await _notifications.Received(1).SendAsync(Sample.PatientId, NotificationCategory.Appointment, "Appointment requires clinic review", Arg.Any<string>(), "/Appointment/Mine");
    }

    [Fact]
    public async Task Concurrent_review_that_loses_conditional_update_returns_false()
    {
        _profiles.GetByUserIdAsync(Sample.DoctorId).Returns(new DoctorProfile { Id = Sample.DoctorId, VerificationStatus = DoctorVerificationStatus.Pending, LicenceExpiryDate = Sample.Now.AddYears(1) });
        _profiles.TryUpdateVerificationAsync(Arg.Any<string>(), Arg.Any<DoctorVerificationStatus>(), Arg.Any<DoctorVerificationStatus>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<DateTime>()).Returns(false);
        Assert.False(await _service.ReviewAsync(Sample.DoctorId, DoctorVerificationStatus.Approved, null, Sample.OtherPatientId));
    }
}
