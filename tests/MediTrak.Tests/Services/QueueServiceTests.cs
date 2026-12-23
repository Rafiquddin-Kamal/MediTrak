using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace MediTrack.Tests.Services;

public sealed class QueueServiceTests
{
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IAppointmentRepository _appointments = Substitute.For<IAppointmentRepository>();
    private readonly IQueueRepository _queue = Substitute.For<IQueueRepository>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly FixedClock _clock = new(Sample.Now);
    private readonly QueueService _service;

    private static readonly Appointment TodayAppointment = new()
    {
        Id = Sample.ItemId,
        PatientId = Sample.PatientId,
        PatientName = "Pat One",
        DoctorId = Sample.DoctorId,
        DoctorName = "Dr. One",
        HospitalId = Sample.UnknownId,
        HospitalName = "Central Hospital",
        StartUtc = new DateTime(2026, 3, 10, 11, 0, 0, DateTimeKind.Utc),
        EndUtc = new DateTime(2026, 3, 10, 11, 30, 0, DateTimeKind.Utc),
        ClinicDate = "2026-03-10",
        Status = AppointmentStatus.Confirmed,
        IsActive = true
    };

    public QueueServiceTests()
    {
        _service = new QueueService(_users, _appointments, _queue, _notifications,
            new ClinicTime("Asia/Dhaka"), _clock, NullLogger<QueueService>.Instance);
        _appointments.GetByIdAsync(TodayAppointment.Id!).Returns(TodayAppointment);
        _queue.NextTokenNumberAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(1);
        _queue.CheckInAsync(Arg.Any<QueueToken>(), Arg.Any<Appointment>(), Arg.Any<DateTime>())
            .Returns(QueueWriteResult.Success);
        _queue.GetQueueAsync(Arg.Any<string>(), Arg.Any<string>()).Returns([]);
        _queue.GetForPatientTodayAsync(Arg.Any<string>(), Arg.Any<string>()).Returns((QueueToken?)null);
        _queue.GetByIdAsync(Arg.Any<string>()).Returns((QueueToken?)null);
        _queue.SetEmergencyAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>()).Returns(true);
        _queue.CallNextAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTime>())
            .Returns(new QueueActionResult(QueueWriteResult.NotFound));
        _queue.CompleteAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTime>())
            .Returns(QueueWriteResult.Success);
    }

    private static RecordActor Receptionist => Sample.ActorWith(Role.Receptionist);
    private static RecordActor Patient => Sample.Patient;

    [Fact]
    public async Task Check_in_is_receptionist_only()
    {
        var result = await _service.CheckInAsync(Patient, TodayAppointment.Id!, false);
        Assert.Equal(QueueOutcome.AccessDenied, result.Outcome);
        await _queue.DidNotReceive().NextTokenNumberAsync(Arg.Any<string>(), Arg.Any<string>());
    }

    [Fact]
    public async Task Check_in_is_allowed_at_exactly_sixty_minutes_before_start()
    {
        var result = await _service.CheckInAsync(Receptionist, TodayAppointment.Id!, false);
        Assert.True(result.Succeeded);
        Assert.Equal(1, result.Value!.TokenNumber);
        Assert.Equal(QueueTokenStatus.Waiting, result.Value.Status);
        await _queue.Received(1).CheckInAsync(Arg.Any<QueueToken>(), TodayAppointment, Sample.Now);
    }

    [Fact]
    public async Task Check_in_one_minute_before_window_is_refused()
    {
        _clock.Now = Sample.Now.AddMinutes(-1);
        var result = await _service.CheckInAsync(Receptionist, TodayAppointment.Id!, false);
        Assert.Equal(QueueOutcome.TooEarly, result.Outcome);
        await _queue.DidNotReceive().NextTokenNumberAsync(Arg.Any<string>(), Arg.Any<string>());
    }

    [Fact]
    public async Task Check_in_for_tomorrow_is_refused()
    {
        var tomorrow = new Appointment
        {
            Id = TodayAppointment.Id, PatientId = Sample.PatientId, PatientName = "Pat One",
            DoctorId = Sample.DoctorId, DoctorName = "Dr. One", HospitalId = Sample.UnknownId,
            StartUtc = TodayAppointment.StartUtc.AddDays(1), EndUtc = TodayAppointment.EndUtc.AddDays(1),
            ClinicDate = "2026-03-11", Status = AppointmentStatus.Confirmed, IsActive = true
        };
        _appointments.GetByIdAsync(tomorrow.Id!).Returns(tomorrow);
        var result = await _service.CheckInAsync(Receptionist, tomorrow.Id!, false);
        Assert.Equal(QueueOutcome.NotFound, result.Outcome);
    }

    [Theory]
    [InlineData(AppointmentStatus.Cancelled, false)]
    [InlineData(AppointmentStatus.Completed, false)]
    [InlineData(AppointmentStatus.CheckedIn, true)]
    [InlineData(AppointmentStatus.Booked, true)]
    public async Task Inactive_or_non_bookable_appointment_is_refused(AppointmentStatus status, bool active)
    {
        var appointment = new Appointment
        {
            Id = TodayAppointment.Id, PatientId = Sample.PatientId, PatientName = "Pat One",
            DoctorId = Sample.DoctorId, DoctorName = "Dr. One", HospitalId = Sample.UnknownId,
            StartUtc = TodayAppointment.StartUtc, EndUtc = TodayAppointment.EndUtc,
            ClinicDate = TodayAppointment.ClinicDate, Status = status, IsActive = active
        };
        _appointments.GetByIdAsync(appointment.Id!).Returns(appointment);
        var result = await _service.CheckInAsync(Receptionist, appointment.Id!, false);
        Assert.Equal(QueueOutcome.NotFound, result.Outcome);
    }

    [Fact]
    public async Task Duplicate_check_in_is_reported()
    {
        _queue.CheckInAsync(Arg.Any<QueueToken>(), Arg.Any<Appointment>(), Arg.Any<DateTime>())
            .Returns(QueueWriteResult.AlreadyCheckedIn);
        var result = await _service.CheckInAsync(Receptionist, TodayAppointment.Id!, false);
        Assert.Equal(QueueOutcome.AlreadyCheckedIn, result.Outcome);
    }

    [Fact]
    public async Task Check_in_notifies_the_patient_after_success()
    {
        var result = await _service.CheckInAsync(Receptionist, TodayAppointment.Id!, true);
        Assert.True(result.Succeeded);
        Assert.True(result.Value!.IsEmergency);
        await _notifications.Received(1).SendAsync(Sample.PatientId, NotificationCategory.Queue,
            "Checked in – token 1", Arg.Any<string>(), "/Queue/Mine");
    }

    [Fact]
    public async Task Patient_status_queries_only_the_signed_in_patient()
    {
        var token = Token(Sample.PatientId, 4);
        _queue.GetForPatientTodayAsync(Sample.PatientId, "2026-03-10").Returns(token);
        _queue.GetQueueAsync(Sample.DoctorId, "2026-03-10").Returns([token]);
        _appointments.GetByIdAsync(token.AppointmentId).Returns(TodayAppointment);

        var result = await _service.GetPatientStatusAsync(Patient);

        Assert.True(result.Succeeded);
        Assert.Equal(4, result.Value!.Token.TokenNumber);
        await _queue.Received(1).GetForPatientTodayAsync(Sample.PatientId, "2026-03-10");
        await _queue.DidNotReceive().GetForPatientTodayAsync(Sample.OtherPatientId, Arg.Any<string>());
    }

    [Fact]
    public async Task Patient_cannot_view_another_patients_token_by_id()
    {
        var result = await _service.SetEmergencyAsync(Patient, Sample.ItemId, true);
        Assert.Equal(QueueOutcome.AccessDenied, result.Outcome);
        await _queue.DidNotReceive().GetByIdAsync(Arg.Any<string>());
    }

    [Fact]
    public async Task Emergency_patients_are_ahead_and_ties_keep_check_in_order()
    {
        var regular = Token(Sample.PatientId, 1, checkedIn: Sample.Now.AddMinutes(-20));
        var emergencyFirst = Token(Sample.OtherPatientId, 2, emergency: true, checkedIn: Sample.Now.AddMinutes(-10));
        var emergencySecond = Token(Sample.UnknownId, 3, emergency: true, checkedIn: Sample.Now.AddMinutes(-5));
        _queue.GetQueueAsync(Sample.DoctorId, "2026-03-10")
            .Returns([regular, emergencySecond, emergencyFirst]);
        _appointments.GetByIdAsync(regular.AppointmentId).Returns(TodayAppointment);
        _appointments.GetByIdAsync(emergencyFirst.AppointmentId).Returns(TodayAppointment);
        _appointments.GetByIdAsync(emergencySecond.AppointmentId).Returns(TodayAppointment);

        var result = await _service.GetDoctorQueueAsync(Sample.Doctor);

        Assert.True(result.Succeeded);
        Assert.Equal(new[] { 2, 3, 1 }, result.Value!.Select(e => e.Token.TokenNumber));
        Assert.Equal(0, result.Value[0].Position);
        Assert.Equal(1, result.Value[1].Position);
        Assert.Equal(2, result.Value[2].Position);
        Assert.Equal(0, result.Value[0].EstimatedWaitMinutes);
        Assert.Equal(30, result.Value[1].EstimatedWaitMinutes);
        Assert.Equal(60, result.Value[2].EstimatedWaitMinutes);
        await _queue.Received(1).GetQueueAsync(Sample.DoctorId, "2026-03-10");
        await _queue.DidNotReceive().GetQueueAsync(Sample.OtherDoctorId, "2026-03-10");
    }

    [Fact]
    public async Task Patient_cannot_view_the_doctor_queue()
    {
        var result = await _service.GetDoctorQueueAsync(Patient);
        Assert.Equal(QueueOutcome.AccessDenied, result.Outcome);
        await _queue.DidNotReceive().GetQueueAsync(Arg.Any<string>(), Arg.Any<string>());
    }

    [Fact]
    public async Task Doctor_can_call_next_and_patient_is_notified()
    {
        var token = Token(Sample.PatientId, 7);
        _queue.CallNextAsync(Sample.DoctorId, "2026-03-10", Sample.Now)
            .Returns(new QueueActionResult(QueueWriteResult.Success, token));
        var result = await _service.CallNextAsync(Sample.Doctor);
        Assert.True(result.Succeeded);
        await _notifications.Received(1).SendAsync(Sample.PatientId, NotificationCategory.Queue,
            Arg.Is<string>(s => s.Contains("Please go")), Arg.Any<string>(), "/Queue/Mine");
    }

    [Fact]
    public async Task Receptionist_cannot_call_next()
    {
        var result = await _service.CallNextAsync(Receptionist);
        Assert.Equal(QueueOutcome.AccessDenied, result.Outcome);
    }

    [Fact]
    public async Task Receptionist_can_mark_a_waiting_token_as_emergency()
    {
        var token = Token(Sample.PatientId, 8);
        _queue.GetByIdAsync(token.Id!).Returns(token);

        var result = await _service.SetEmergencyAsync(Receptionist, token.Id!, true);

        Assert.True(result.Succeeded);
        await _queue.Received(1).SetEmergencyAsync(token.Id!, Sample.DoctorId, true);
    }

    [Fact]
    public async Task Doctor_cannot_manage_another_doctors_token()
    {
        var token = Token(Sample.PatientId, 9);
        token.DoctorId = Sample.OtherDoctorId;
        _queue.GetByIdAsync(token.Id!).Returns(token);
        var result = await _service.SetEmergencyAsync(Sample.Doctor, token.Id!, true);
        Assert.Equal(QueueOutcome.AccessDenied, result.Outcome);
    }

    private static QueueToken Token(string patientId, int number, bool emergency = false, DateTime? checkedIn = null) => new()
    {
        Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(),
        AppointmentId = Sample.ItemId,
        DoctorId = Sample.DoctorId,
        DoctorName = "Dr. One",
        PatientId = patientId,
        PatientName = "Patient " + number,
        HospitalId = Sample.UnknownId,
        ClinicDate = "2026-03-10",
        TokenNumber = number,
        IsEmergency = emergency,
        Status = QueueTokenStatus.Waiting,
        CheckedInAt = checkedIn ?? Sample.Now
    };
}
