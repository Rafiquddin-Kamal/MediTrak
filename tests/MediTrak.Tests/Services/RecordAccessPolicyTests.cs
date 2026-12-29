using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MediTrack.Tests.Services;

public class RecordAccessPolicyTests
{
    private readonly IRecordAccessRepository _access = Substitute.For<IRecordAccessRepository>();
    private readonly IAppointmentRepository _appointments = Substitute.For<IAppointmentRepository>();
    private readonly FixedClock _clock = new(Sample.Now);
    private readonly List<AccessLog> _log = [];

    public RecordAccessPolicyTests()
    {
        _access.GetConsentAsync(default!, default!).ReturnsForAnyArgs((AccessConsent?)null);
        _access.AddLogAsync(Arg.Do<AccessLog>(_log.Add)).Returns(Task.CompletedTask);
        // Like the real query: only requests strictly after the given time.
        _access.GetLatestEmergencyAsync(default!, default!, default).ReturnsForAnyArgs(c =>
            _emergencyAt > c.ArgAt<DateTime>(2) ? new AccessLog { At = _emergencyAt.Value } : null);
    }

    private DateTime? _emergencyAt;

    /// <summary>A new policy per call, like a new request.</summary>
    private Task<bool> View(RecordActor actor, string patientId = Sample.PatientId) =>
        new ConsentRecordAccessPolicy(_access, _appointments, _clock).CanViewAsync(actor, patientId, RecordArea.Visit);

    private void Decided(ConsentStatus status, DateTime? at = null) =>
        _access.GetConsentAsync(Sample.PatientId, Sample.DoctorId).Returns(new AccessConsent { Status = status, DecidedAt = at ?? Sample.Now.AddDays(-1) });

    private void HasAppointment() => _appointments.HasWithDoctorAsync(Sample.PatientId, Sample.DoctorId).Returns(true);

    private void AssertLogged(bool allowed, AccessBasis basis)
    {
        var entry = _log[^1];
        Assert.Equal((allowed, basis, RecordArea.Visit, Sample.PatientId, _clock.Now), (entry.Allowed, entry.Basis, entry.Area, entry.PatientId, entry.At));
    }

    [Fact]
    public async Task Doctor_without_consent_or_appointment_is_refused_and_logged()
    {
        Assert.False(await View(Sample.Doctor));
        AssertLogged(false, AccessBasis.None);
        Assert.Equal((Sample.DoctorId, "Dr. One", Role.Doctor), (_log[0].ActorId, _log[0].ActorName, _log[0].ActorRole));
    }

    [Fact]
    public async Task Consent_gives_access_without_an_appointment()
    {
        Decided(ConsentStatus.Granted);
        Assert.True(await View(Sample.Doctor));
        AssertLogged(true, AccessBasis.Consent);
        Assert.False(await View(Sample.OtherDoctor));   // consent is for one doctor
    }

    [Fact]
    public async Task Appointment_gives_access_until_the_patient_revokes_it()
    {
        HasAppointment();
        Assert.True(await View(Sample.Doctor));
        AssertLogged(true, AccessBasis.Appointment);

        Decided(ConsentStatus.Revoked);   // mid-session: the next request is refused
        Assert.False(await View(Sample.Doctor));
        AssertLogged(false, AccessBasis.None);
    }

    [Theory]
    [InlineData(AppointmentStatus.Booked, true), InlineData(AppointmentStatus.Confirmed, true), InlineData(AppointmentStatus.CheckedIn, true)]
    [InlineData(AppointmentStatus.InConsultation, true), InlineData(AppointmentStatus.Completed, true)]
    [InlineData(AppointmentStatus.Cancelled, false), InlineData(AppointmentStatus.NoShow, false)]
    public void Cancelled_and_missed_appointments_give_no_access(AppointmentStatus status, bool gives) =>
        Assert.Equal(gives, ConsentRecordAccessPolicy.GivesAccess(status));

    [Fact]
    public async Task Emergency_works_for_just_under_an_hour_even_after_a_revocation()
    {
        Decided(ConsentStatus.Revoked);
        _emergencyAt = Sample.Now;
        _clock.Now = Sample.Now.AddMinutes(60).AddSeconds(-1);
        Assert.True(await View(Sample.Doctor));
        AssertLogged(true, AccessBasis.Emergency);

        _clock.Now = Sample.Now.AddMinutes(60);
        Assert.False(await View(Sample.Doctor));
    }

    [Fact]
    public async Task Revoking_after_the_emergency_request_ends_it()
    {
        _emergencyAt = Sample.Now;
        _clock.Now = Sample.Now.AddMinutes(10);
        Assert.True(await View(Sample.Doctor));
        Decided(ConsentStatus.Revoked, Sample.Now.AddMinutes(5));
        Assert.False(await View(Sample.Doctor));
    }

    [Fact]
    public async Task Patient_sees_only_their_own_record()
    {
        Assert.True(await View(Sample.Patient));
        AssertLogged(true, AccessBasis.OwnRecord);
        Assert.False(await View(Sample.Patient, Sample.OtherPatientId));
        Assert.Equal((false, Sample.OtherPatientId), (_log[^1].Allowed, _log[^1].PatientId));
    }

    [Theory]
    [InlineData(Role.Receptionist), InlineData(Role.Pharmacist), InlineData(Role.Admin)]
    public async Task Other_roles_are_refused_and_logged(Role role)
    {
        Assert.False(await View(Sample.ActorWith(role)));
        AssertLogged(false, AccessBasis.None);
    }

    [Fact]
    public async Task One_request_logs_one_entry_per_patient()
    {
        Decided(ConsentStatus.Granted);
        var policy = new ConsentRecordAccessPolicy(_access, _appointments, _clock);
        Assert.True(await policy.CanViewAsync(Sample.Doctor, Sample.PatientId, RecordArea.Visit));
        Assert.True(await policy.CanViewAsync(Sample.Doctor, Sample.PatientId, RecordArea.HealthRecord));
        Assert.Equal(RecordArea.Visit, Assert.Single(_log).Area);
        Assert.False(await policy.CanViewAsync(Sample.Doctor, Sample.OtherPatientId, RecordArea.Visit));
        Assert.Equal(2, _log.Count);
    }

    [Fact]
    public async Task Record_is_not_shown_when_the_view_cannot_be_logged()
    {
        Decided(ConsentStatus.Granted);
        _access.AddLogAsync(default!).ThrowsAsyncForAnyArgs(new TimeoutException());
        await Assert.ThrowsAsync<TimeoutException>(() => View(Sample.Doctor));
    }
}
