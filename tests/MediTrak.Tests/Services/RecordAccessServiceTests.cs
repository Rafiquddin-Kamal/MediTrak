using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MediTrack.Tests.Services;

public class RecordAccessServiceTests
{
    private const string Reason = "Unconscious on arrival";
    private readonly IRecordAccessRepository _access = Substitute.For<IRecordAccessRepository>();
    private readonly IAppointmentRepository _appointments = Substitute.For<IAppointmentRepository>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IDoctorProfileRepository _doctors = Substitute.For<IDoctorProfileRepository>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly User _doctor = new() { Id = Sample.DoctorId, Name = "Dr. One", Role = Role.Doctor, IsActive = true };
    private readonly DoctorProfile _profile = new() { Id = Sample.DoctorId, VerificationStatus = DoctorVerificationStatus.Approved };
    private readonly RecordAccessService _service;

    public RecordAccessServiceTests()
    {
        _service = new RecordAccessService(_access, _appointments, _users, _doctors, _notifications, new FixedClock(Sample.Now), NullLogger<RecordAccessService>.Instance);
        _users.GetByIdAsync(Sample.DoctorId).Returns(_doctor);
        _users.GetByIdAsync(Sample.PatientId).Returns(Sample.PatientUser());
        _doctors.GetByUserIdAsync(Sample.DoctorId).Returns(_profile);
        _doctors.GetByVerificationStatusAsync(DoctorVerificationStatus.Approved).Returns([]);
        _users.GetByIdsAsync(default!).ReturnsForAnyArgs([]);
        _access.GetConsentsAsync(default!).ReturnsForAnyArgs([]);
        _access.GetLogAsync(default!, default, default).ReturnsForAnyArgs([]);
        _appointments.GetForPatientAsync(default!).ReturnsForAnyArgs([]);
    }

    private static Appointment With(string doctorId, string name, AppointmentStatus status = AppointmentStatus.Completed) =>
        new() { DoctorId = doctorId, DoctorName = name, Status = status };

    // ---- the patient's decision

    [Theory]
    [InlineData(ConsentStatus.Granted), InlineData(ConsentStatus.Revoked)]
    public async Task Decision_is_saved_for_the_signed_in_patient(ConsentStatus decision)
    {
        Assert.Equal("Dr. One", (await _service.DecideAsync(Sample.Patient, Sample.DoctorId, decision)).Value);
        await _access.Received(1).SetConsentAsync(Sample.PatientId, Sample.DoctorId, "Dr. One", decision, Sample.Now);
    }

    [Theory]
    [InlineData(DoctorVerificationStatus.Pending), InlineData(DoctorVerificationStatus.Rejected), InlineData(DoctorVerificationStatus.Suspended)]
    public async Task Unapproved_doctor_cannot_be_granted_but_can_be_revoked(DoctorVerificationStatus status)
    {
        _profile.VerificationStatus = status;
        Assert.Equal(RecordOutcome.Invalid, (await _service.DecideAsync(Sample.Patient, Sample.DoctorId, ConsentStatus.Granted)).Outcome);
        Assert.True((await _service.DecideAsync(Sample.Patient, Sample.DoctorId, ConsentStatus.Revoked)).Succeeded);
    }

    [Theory]
    [InlineData("bad-id"), InlineData(Sample.UnknownId), InlineData(Sample.PatientId)]
    public async Task Only_doctors_can_be_chosen(string id)
    {
        Assert.Equal(RecordOutcome.NotFound, (await _service.DecideAsync(Sample.Patient, id, ConsentStatus.Granted)).Outcome);
        await _access.DidNotReceiveWithAnyArgs().SetConsentAsync(default!, default!, default!, default, default);
    }

    [Theory]
    [InlineData(Role.Doctor), InlineData(Role.Receptionist), InlineData(Role.Pharmacist), InlineData(Role.Admin)]
    public async Task Only_patients_decide_and_see_the_log(Role role)
    {
        Assert.Equal(RecordOutcome.AccessDenied, (await _service.DecideAsync(Sample.ActorWith(role), Sample.DoctorId, ConsentStatus.Granted)).Outcome);
        Assert.Equal(RecordOutcome.AccessDenied, (await _service.GetOverviewAsync(Sample.ActorWith(role), 1)).Outcome);
        await _access.DidNotReceiveWithAnyArgs().GetLogAsync(default!, default, default);
    }

    // ---- the overview

    [Fact]
    public async Task Overview_combines_decisions_and_appointments_and_the_decision_wins()
    {
        _access.GetConsentsAsync(Sample.PatientId).Returns([new AccessConsent { DoctorId = Sample.DoctorId, DoctorName = "Dr. One", Status = ConsentStatus.Revoked }]);
        _appointments.GetForPatientAsync(Sample.PatientId).Returns([
            With(Sample.DoctorId, "Dr. One"), With(Sample.OtherDoctorId, "Dr. Two"), With(Sample.OtherDoctorId, "Dr. Two"),
            With(Sample.UnknownId, "Dr. Cancelled", AppointmentStatus.Cancelled)]);
        _users.GetByIdsAsync(default!).ReturnsForAnyArgs([_doctor, new User { Id = Sample.UnknownId, Name = "Dr. New", Role = Role.Doctor, IsActive = true }]);

        var overview = (await _service.GetOverviewAsync(Sample.Patient, 1)).Value!;

        Assert.Equal([(Sample.DoctorId, AccessBasis.None), (Sample.OtherDoctorId, AccessBasis.Appointment)], overview.Doctors.Select(d => (d.DoctorId, d.Basis)));
        Assert.Equal([Sample.UnknownId], overview.CanBeGranted.Select(d => d.Id));
    }

    [Theory]
    [InlineData(50, 50, false), InlineData(51, 50, true)]
    public async Task Log_page_knows_whether_there_is_more(int found, int shown, bool more)
    {
        _access.GetLogAsync(Sample.PatientId, 50, 51).Returns(Enumerable.Range(0, found).Select(_ => new AccessLog()).ToList());
        var overview = (await _service.GetOverviewAsync(Sample.Patient, 2)).Value!;
        Assert.Equal((shown, more, 2), (overview.Log.Count, overview.HasMore, overview.Page));
    }

    [Theory]
    [InlineData(-5), InlineData(0), InlineData(int.MaxValue)]
    public async Task Strange_page_numbers_never_give_a_negative_skip(int page)
    {
        await _service.GetOverviewAsync(Sample.Patient, page);
        await _access.Received(1).GetLogAsync(Sample.PatientId, Arg.Is<int>(s => s >= 0), 51);
    }

    // ---- emergency access

    [Fact]
    public async Task Emergency_logs_the_reason_and_tells_the_patient()
    {
        Assert.True((await _service.RequestEmergencyAsync(Sample.Doctor, Sample.PatientId, $"  {Reason} ")).Succeeded);
        await _access.Received(1).AddLogAsync(Arg.Is<AccessLog>(l => l.Area == RecordArea.EmergencyRequest && l.Reason == Reason && l.Allowed &&
            l.PatientId == Sample.PatientId && l.ActorId == Sample.DoctorId && l.At == Sample.Now));
        await _notifications.Received(1).SendAsync(Sample.PatientId, NotificationCategory.MedicalRecord, Arg.Any<string>(), Arg.Any<string>(), "/RecordAccess");
    }

    [Theory]
    [InlineData(9, false), InlineData(10, true), InlineData(500, true), InlineData(501, false)]
    public async Task Reason_needs_10_to_500_characters(int length, bool allowed)
    {
        var result = await _service.RequestEmergencyAsync(Sample.Doctor, Sample.PatientId, new string('x', length));
        Assert.Equal(allowed ? RecordOutcome.Success : RecordOutcome.Invalid, result.Outcome);
    }

    [Theory]
    [InlineData(null), InlineData(""), InlineData("                    ")]
    public async Task Missing_reason_is_refused_and_opens_nothing(string? reason)
    {
        Assert.Equal(RecordOutcome.Invalid, (await _service.RequestEmergencyAsync(Sample.Doctor, Sample.PatientId, reason)).Outcome);
        await _access.DidNotReceiveWithAnyArgs().AddLogAsync(default!);
    }

    [Theory]
    [InlineData(true, DoctorVerificationStatus.Pending), InlineData(true, DoctorVerificationStatus.Suspended), InlineData(false, DoctorVerificationStatus.Approved)]
    public async Task Unverified_or_inactive_doctor_is_refused(bool active, DoctorVerificationStatus status)
    {
        (_doctor.IsActive, _profile.VerificationStatus) = (active, status);
        Assert.Equal(RecordOutcome.AccessDenied, (await _service.RequestEmergencyAsync(Sample.Doctor, Sample.PatientId, Reason)).Outcome);
        await _access.DidNotReceiveWithAnyArgs().AddLogAsync(default!);
    }

    [Fact]
    public async Task Patients_cannot_use_it_and_the_target_must_be_a_patient()
    {
        Assert.Equal(RecordOutcome.AccessDenied, (await _service.RequestEmergencyAsync(Sample.Patient, Sample.OtherPatientId, Reason)).Outcome);
        Assert.Equal(RecordOutcome.NotFound, (await _service.RequestEmergencyAsync(Sample.Doctor, Sample.DoctorId, Reason)).Outcome);
        Assert.Equal(RecordOutcome.NotFound, (await _service.RequestEmergencyAsync(Sample.Doctor, "bad-id", Reason)).Outcome);
    }

    [Fact]
    public async Task A_failed_notification_does_not_block_emergency_care()
    {
        _notifications.SendAsync(default!, default, default!, default!).ThrowsAsyncForAnyArgs(new TimeoutException());
        Assert.True((await _service.RequestEmergencyAsync(Sample.Doctor, Sample.PatientId, Reason)).Succeeded);
    }
}
