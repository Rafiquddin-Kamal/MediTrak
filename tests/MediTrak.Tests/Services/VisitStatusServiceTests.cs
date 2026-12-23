using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace MediTrack.Tests.Services;

public class VisitStatusServiceTests
{
    private const string AppointmentId = "64b0000000000000000000d1";
    private readonly IAppointmentRepository _appointments = Substitute.For<IAppointmentRepository>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IPatientProfileRepository _patients = Substitute.For<IPatientProfileRepository>();
    private readonly FixedClock _clock = new(Sample.Now);
    private readonly VisitStatusService _service;

    public VisitStatusServiceTests() => _service = new VisitStatusService(_appointments, _notifications, _patients, _clock,
        new MediTrack.Web.Infrastructure.ClinicTime("Asia/Dhaka"), NullLogger<VisitStatusService>.Instance);

    private static Appointment Booking(AppointmentStatus status = AppointmentStatus.Booked) => new()
    {
        Id = AppointmentId, PatientId = Sample.PatientId, PatientName = "Pat One", DoctorId = Sample.DoctorId,
        DoctorName = "Dr. One", StartUtc = Sample.Now.AddHours(2), EndUtc = Sample.Now.AddHours(2).AddMinutes(30),
        Status = status, IsActive = true
    };

    [Fact]
    public async Task Patient_can_confirm_own_future_booked_appointment()
    {
        var appointment = Booking();
        _appointments.GetByIdAsync(AppointmentId).Returns(appointment);
        _appointments.TryTransitionStatusAsync(AppointmentId, AppointmentStatus.Booked, AppointmentStatus.Confirmed, true, Sample.Now)
            .Returns(true);

        var result = await _service.ConfirmAsync(Sample.Patient, AppointmentId);

        Assert.True(result.Succeeded);
        await _appointments.Received(1).TryTransitionStatusAsync(AppointmentId, AppointmentStatus.Booked,
            AppointmentStatus.Confirmed, true, Sample.Now);
    }

    [Fact]
    public async Task Confirmation_returns_not_found_for_a_missing_appointment()
    {
        _appointments.GetByIdAsync(AppointmentId).Returns((Appointment?)null);

        var result = await _service.ConfirmAsync(Sample.Patient, AppointmentId);

        Assert.Equal(VisitStatusOutcome.NotFound, result.Outcome);
        await _appointments.DidNotReceive().TryTransitionStatusAsync(Arg.Any<string>(), Arg.Any<AppointmentStatus>(),
            Arg.Any<AppointmentStatus>(), Arg.Any<bool>(), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task Confirmation_rejects_an_appointment_that_has_already_started()
    {
        var appointment = Booking();
        appointment.StartUtc = Sample.Now;
        _appointments.GetByIdAsync(AppointmentId).Returns(appointment);

        var result = await _service.ConfirmAsync(Sample.Patient, AppointmentId);

        Assert.Equal(VisitStatusOutcome.InvalidTransition, result.Outcome);
        await _appointments.DidNotReceive().TryTransitionStatusAsync(Arg.Any<string>(), Arg.Any<AppointmentStatus>(),
            Arg.Any<AppointmentStatus>(), Arg.Any<bool>(), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task Confirmation_rejects_an_inactive_booking()
    {
        var appointment = Booking();
        appointment.IsActive = false;
        _appointments.GetByIdAsync(AppointmentId).Returns(appointment);

        var result = await _service.ConfirmAsync(Sample.Patient, AppointmentId);

        Assert.Equal(VisitStatusOutcome.InvalidTransition, result.Outcome);
    }

    [Fact]
    public async Task Another_patient_cannot_confirm_the_booking()
    {
        _appointments.GetByIdAsync(AppointmentId).Returns(Booking());
        var actor = new RecordActor(Sample.OtherPatientId, "Other", Role.Patient);

        var result = await _service.ConfirmAsync(actor, AppointmentId);

        Assert.Equal(VisitStatusOutcome.AccessDenied, result.Outcome);
        await _appointments.DidNotReceive().TryTransitionStatusAsync(Arg.Any<string>(), Arg.Any<AppointmentStatus>(),
            Arg.Any<AppointmentStatus>(), Arg.Any<bool>(), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task Receptionist_cannot_confirm_for_patient()
    {
        var actor = new RecordActor("64b000000000000000000031", "Desk", Role.Receptionist);
        var result = await _service.ConfirmAsync(actor, AppointmentId);
        Assert.Equal(VisitStatusOutcome.AccessDenied, result.Outcome);
    }

    [Fact]
    public async Task Already_confirmed_appointment_cannot_be_confirmed_again()
    {
        _appointments.GetByIdAsync(AppointmentId).Returns(Booking(AppointmentStatus.Confirmed));
        var result = await _service.ConfirmAsync(Sample.Patient, AppointmentId);
        Assert.Equal(VisitStatusOutcome.InvalidTransition, result.Outcome);
    }

    [Fact]
    public async Task Confirmation_rejects_a_concurrent_status_change()
    {
        _appointments.GetByIdAsync(AppointmentId).Returns(Booking());
        _appointments.TryTransitionStatusAsync(Arg.Any<string>(), Arg.Any<AppointmentStatus>(),
            Arg.Any<AppointmentStatus>(), Arg.Any<bool>(), Arg.Any<DateTime>()).Returns(false);
        var result = await _service.ConfirmAsync(Sample.Patient, AppointmentId);
        Assert.Equal(VisitStatusOutcome.InvalidTransition, result.Outcome);
    }

    [Fact]
    public void No_show_grace_period_is_fifteen_minutes() =>
        Assert.Equal(TimeSpan.FromMinutes(15), VisitStatusService.NoShowGracePeriod);

    [Fact]
    public async Task ProcessNoShows_uses_exact_fifteen_minute_cutoff_and_returns_processed_count()
    {
        var noShows = new List<Appointment> { Booking(), Booking(), Booking() };
        noShows[1].Id = "64b0000000000000000000d2";
        noShows[2].Id = "64b0000000000000000000d3";
        _appointments.MarkOverdueNoShowsAsync(Arg.Any<DateTime>(), Arg.Any<DateTime>()).Returns(noShows);

        var result = await _service.ProcessNoShowsAsync();

        Assert.Equal(3, result);
        await _appointments.Received(1).MarkOverdueNoShowsAsync(
            Sample.Now.AddMinutes(-15), Sample.Now);
    }

    [Fact]
    public async Task ProcessNoShows_notifies_both_patient_and_doctor_for_each_no_show()
    {
        var appointment = Booking();
        _appointments.MarkOverdueNoShowsAsync(Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(new List<Appointment> { appointment });
        _notifications.SendAsync(Arg.Any<string>(), Arg.Any<NotificationCategory>(), Arg.Any<string>(),
            Arg.Any<string>(), Arg.Any<string?>()).Returns(Task.FromResult<Notification?>(null));

        var result = await _service.ProcessNoShowsAsync();

        Assert.Equal(1, result);
        await _notifications.Received(1).SendAsync(appointment.PatientId, NotificationCategory.Appointment,
            "Appointment marked as no-show", Arg.Is<string>(m => m.Contains("15 minutes")), "/Appointment/Mine");
        await _notifications.Received(1).SendAsync(appointment.DoctorId, NotificationCategory.Appointment,
            "Patient marked as no-show", Arg.Is<string>(m => m.Contains(appointment.PatientName)), "/Appointment/Schedule");
    }

    [Fact]
    public async Task Patient_notification_failure_does_not_prevent_doctor_notification()
    {
        var appointment = Booking();
        _appointments.MarkOverdueNoShowsAsync(Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(new List<Appointment> { appointment });
        _notifications.SendAsync(appointment.PatientId, NotificationCategory.Appointment, Arg.Any<string>(),
            Arg.Any<string>(), Arg.Any<string?>()).Returns(Task.FromException<Notification?>(new InvalidOperationException("patient notification unavailable")));
        _notifications.SendAsync(appointment.DoctorId, NotificationCategory.Appointment, Arg.Any<string>(),
            Arg.Any<string>(), Arg.Any<string?>()).Returns(Task.FromResult<Notification?>(null));

        var result = await _service.ProcessNoShowsAsync();

        Assert.Equal(1, result);
        await _notifications.Received(1).SendAsync(appointment.DoctorId, NotificationCategory.Appointment,
            "Patient marked as no-show", Arg.Any<string>(), "/Appointment/Schedule");
    }

    [Fact]
    public async Task Doctor_notification_failure_does_not_undo_no_show_or_throw()
    {
        var appointment = Booking();
        _appointments.MarkOverdueNoShowsAsync(Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(new List<Appointment> { appointment });
        _notifications.SendAsync(appointment.PatientId, NotificationCategory.Appointment, Arg.Any<string>(),
            Arg.Any<string>(), Arg.Any<string?>()).Returns(Task.FromResult<Notification?>(null));
        _notifications.SendAsync(appointment.DoctorId, NotificationCategory.Appointment, Arg.Any<string>(),
            Arg.Any<string>(), Arg.Any<string?>()).Returns(Task.FromException<Notification?>(new InvalidOperationException("doctor notification unavailable")));

        var result = await _service.ProcessNoShowsAsync();

        Assert.Equal(1, result);
        await _notifications.Received(1).SendAsync(appointment.PatientId, NotificationCategory.Appointment,
            "Appointment marked as no-show", Arg.Any<string>(), "/Appointment/Mine");
    }

    [Fact]
    public async Task Each_no_show_records_a_booking_policy_strike()
    {
        var appointment = Booking();
        _appointments.MarkOverdueNoShowsAsync(Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(new List<Appointment> { appointment });

        await _service.ProcessNoShowsAsync();

        await _patients.Received(1).RegisterBookingStrikeAsync(appointment.PatientId, Sample.Now);
    }

    [Fact]
    public async Task ProcessNoShows_observes_cancellation_before_repository_access()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _service.ProcessNoShowsAsync(cancellation.Token));
        await _appointments.DidNotReceive().MarkOverdueNoShowsAsync(Arg.Any<DateTime>(), Arg.Any<DateTime>());
    }
}

