using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MediTrack.Tests.Services;

/// <summary>F14 – the rules and their time limits, with substitute repositories. Sample.Now = 16:00 Dhaka, 10 March.</summary>
public class ReminderServiceTests
{
    private const string AppointmentId = "64b0000000000000000000d1";
    private const string OtherAppointmentId = "64b0000000000000000000d2";
    private const string SlotId = "64b0000000000000000000c1";
    private const string NotificationId = "64b0000000000000000000b1";
    private const int Hour = 3600;

    private readonly IReminderRepository _reminders = Substitute.For<IReminderRepository>();
    private readonly IAppointmentRepository _appointments = Substitute.For<IAppointmentRepository>();
    private readonly IDoctorLeaveRepository _leave = Substitute.For<IDoctorLeaveRepository>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IWaitlistService _waitlist = Substitute.For<IWaitlistService>();
    private readonly List<Appointment> _stored = [];
    private readonly List<Reminder> _storedReminders = [];
    private readonly ReminderService _service;

    public ReminderServiceTests()
    {
        _service = new ReminderService(_reminders, _appointments, _leave, _notifications, _waitlist,
            new ClinicTime("Asia/Dhaka"), new FixedClock(Sample.Now), NullLogger<ReminderService>.Instance);

        _appointments.GetByIdsAsync(default!).ReturnsForAnyArgs(_ => _stored.ToList());
        _appointments.GetUnconfirmedStartingAsync(default, default).ReturnsForAnyArgs(call => _stored.Where(a =>
            a.Status == AppointmentStatus.Booked && a.StartUtc > call.ArgAt<DateTime>(0) && a.StartUtc <= call.ArgAt<DateTime>(1)).ToList());
        _appointments.CancelAndReleaseSlotAsync(default!, default!, default, default).ReturnsForAnyArgs(CancelWriteResult.Cancelled);
        _reminders.GetForAppointmentsAsync(default!).ReturnsForAnyArgs(_ => _storedReminders.ToList());
        _reminders.GetOpenAsync().Returns(_ => _storedReminders.Where(r => r.Status is ReminderStatus.Pending or ReminderStatus.Sent).ToList());
        _reminders.TryClaimAsync(default!, default, default).ReturnsForAnyArgs(call => new Reminder { Id = "r-" + call.Arg<Appointment>()?.Id });
        _reminders.MarkSentAsync(default!, default, default).ReturnsForAnyArgs(true);
        _reminders.CloseAsync(default!, default, default).ReturnsForAnyArgs(true);
        _notifications.SendAsync(default!, default, default!, default!, default).ReturnsForAnyArgs(new Notification { Id = NotificationId });
    }

    private Appointment Store(int secondsAhead, AppointmentStatus status = AppointmentStatus.Booked, string id = AppointmentId)
    {
        var start = Sample.Now.AddSeconds(secondsAhead);
        var appointment = new Appointment
        {
            Id = id, SlotId = SlotId, PatientId = Sample.PatientId, PatientName = "Pat One", DoctorId = Sample.DoctorId,
            DoctorName = "Dr. One", HospitalName = "Demo Hospital", StartUtc = start, EndUtc = start.AddMinutes(30),
            Status = status, IsActive = status is not (AppointmentStatus.Cancelled or AppointmentStatus.NoShow)
        };
        _stored.Add(appointment);
        return appointment;
    }

    private void Reminded(Appointment appointment, ReminderStatus status = ReminderStatus.Sent) => _storedReminders.Add(new Reminder
    {
        Id = "r-" + appointment.Id, AppointmentId = appointment.Id!, PatientId = appointment.PatientId,
        StartUtc = appointment.StartUtc, Status = status, NotificationId = NotificationId
    });

    private Task<ReminderRun> Run() => _service.ProcessAsync(TestContext.Current.CancellationToken);

    private Task NothingCancelled() => _appointments.DidNotReceiveWithAnyArgs().CancelAndReleaseSlotAsync(default!, default!, default, default);

    // ------------------------------------------------------------------ rule 1: who has to confirm

    [Theory]
    [InlineData(3 * Hour, AppointmentStatus.Booked)]
    [InlineData(3 * Hour - 1, AppointmentStatus.Confirmed)]
    [InlineData(60, AppointmentStatus.Confirmed)]
    [InlineData(48 * Hour, AppointmentStatus.Booked)]
    public void Less_than_three_hours_ahead_needs_no_confirmation(int secondsAhead, AppointmentStatus expected) =>
        Assert.Equal(expected, ReminderService.StatusFor(Sample.Now.AddSeconds(secondsAhead), Sample.Now));

    // ------------------------------------------------------------------ rule 2: reminders

    [Theory]
    [InlineData(24 * Hour + 1, 0)]
    [InlineData(24 * Hour, 1)]
    [InlineData(5 * Hour, 1)]               // booked less than 24 hours ahead: reminded straight away
    [InlineData(3 * Hour - 30, 1)]          // booked just over 3 hours ahead, picked up by the next pass
    [InlineData(170 * 60 + 1, 1)]
    [InlineData(170 * 60, 0)]
    public async Task A_reminder_is_sent_from_24_hours_until_2h50_before_the_start(int secondsAhead, int expected)
    {
        Store(secondsAhead);
        Assert.Equal(new ReminderRun(expected, 0), await Run());
        await _notifications.Received(expected).SendAsync(Sample.PatientId, NotificationCategory.Appointment,
            ReminderService.ReminderTitle, Arg.Any<string>(), "/Appointment/Mine");
    }

    [Fact]
    public async Task The_reminder_names_the_visit_and_the_deadline_and_is_recorded()
    {
        Store(24 * Hour);
        await Run();
        await _notifications.Received(1).SendAsync(Sample.PatientId, NotificationCategory.Appointment, ReminderService.ReminderTitle,
            Arg.Is<string>(m => m.Contains("Dr. One") && m.Contains("11 Mar 2026, 4:00 PM") && m.Contains("by 11 Mar 2026, 2:00 PM")), "/Appointment/Mine");
        await _reminders.Received(1).MarkSentAsync("r-" + AppointmentId, NotificationId, Sample.Now);
    }

    [Fact]
    public async Task A_second_pass_sends_nothing()
    {
        Reminded(Store(5 * Hour));
        Assert.Equal(new ReminderRun(0, 0), await Run());
        await _reminders.DidNotReceiveWithAnyArgs().TryClaimAsync(default!, default, default);
    }

    [Fact]
    public async Task A_reminder_for_another_time_does_not_count_for_the_new_time()
    {
        var appointment = Store(5 * Hour);
        Reminded(appointment);
        appointment.StartUtc = Sample.Now.AddHours(8);

        Assert.Equal(1, (await Run()).Sent);
        await _reminders.Received(1).CloseAsync("r-" + AppointmentId, ReminderStatus.Cancelled, Sample.Now);
        await _notifications.Received(1).MarkAsReadAsync(Sample.PatientId, NotificationId);
    }

    [Fact]
    public async Task A_worker_that_cannot_claim_the_reminder_sends_nothing()
    {
        Store(5 * Hour);
        _reminders.TryClaimAsync(default!, default, default).ReturnsForAnyArgs((Reminder?)null);
        Assert.Equal(0, (await Run()).Sent);
        await _notifications.DidNotReceiveWithAnyArgs().SendAsync(default!, default, default!, default!, default);
    }

    [Theory]
    [InlineData(true), InlineData(false)]
    public async Task An_undelivered_reminder_is_not_recorded_as_sent(bool throws)
    {
        Store(5 * Hour);
        if (throws) _notifications.SendAsync(default!, default, default!, default!, default).ThrowsAsyncForAnyArgs(new TimeoutException());
        else _notifications.SendAsync(default!, default, default!, default!, default).ReturnsForAnyArgs((Notification?)null);

        Assert.Equal(0, (await Run()).Sent);
        await _reminders.DidNotReceiveWithAnyArgs().MarkSentAsync(default!, default, default);
    }

    [Fact]
    public async Task One_failing_appointment_does_not_stop_the_others()
    {
        var bad = Store(5 * Hour);
        Store(6 * Hour, id: OtherAppointmentId);
        _reminders.TryClaimAsync(bad, Arg.Any<DateTime>(), Arg.Any<DateTime>()).ThrowsAsync(new TimeoutException());
        Assert.Equal(1, (await Run()).Sent);
    }

    // ------------------------------------------------------------------ rules 3–5: automatic cancellation

    [Theory]
    [InlineData(2 * Hour + 1, 0)]
    [InlineData(2 * Hour, 1)]
    [InlineData(1, 1)]
    [InlineData(0, 0)]          // started: F11's no-show rule applies instead
    public async Task An_unconfirmed_visit_is_cancelled_from_two_hours_before_the_start(int secondsAhead, int expected)
    {
        Reminded(Store(secondsAhead));
        Assert.Equal(new ReminderRun(0, expected), await Run());
    }

    [Fact]
    public async Task Automatic_cancellation_adds_no_strike_frees_the_slot_and_tells_both()
    {
        var appointment = Store(2 * Hour);
        Reminded(appointment);
        await Run();

        await _appointments.Received(1).CancelAndReleaseSlotAsync(appointment, Arg.Any<string>(), SlotRelease.Open, Sample.Now,
            enforcePatientChangeCutoff: false, recordLateCancellationStrike: false, onlyIfUnconfirmed: true);
        await _waitlist.Received(1).AllocateFreedSlotAsync(SlotId);
        await _notifications.Received(1).SendAsync(Sample.PatientId, NotificationCategory.Appointment, AppointmentNotices.CancelledTitle,
            Arg.Is<string>(m => m.Contains("does not count")), "/Appointment/Book");
        await _notifications.Received(1).SendAsync(Sample.DoctorId, NotificationCategory.Appointment, "Appointment cancelled",
            Arg.Any<string>(), "/Appointment/Schedule");
        await _reminders.Received(1).CloseAsync("r-" + AppointmentId, ReminderStatus.AutoCancelled, Sample.Now);
        await _notifications.Received(1).MarkAsReadAsync(Sample.PatientId, NotificationId);
    }

    [Fact]
    public async Task A_visit_confirmed_at_2h01m_is_kept()
    {
        Reminded(Store(2 * Hour, AppointmentStatus.Confirmed));   // confirmed a minute ago
        Assert.Equal(new ReminderRun(0, 0), await Run());
        await NothingCancelled();
        await _reminders.Received(1).CloseAsync("r-" + AppointmentId, ReminderStatus.Confirmed, Sample.Now);
        await _notifications.Received(1).MarkAsReadAsync(Sample.PatientId, NotificationId);
    }

    [Theory]
    [InlineData(null), InlineData(ReminderStatus.Pending)]
    public async Task A_visit_whose_reminder_was_never_sent_is_not_cancelled(ReminderStatus? status)
    {
        var appointment = Store(Hour);
        if (status is { } s) Reminded(appointment, s);
        Assert.Equal(new ReminderRun(0, 0), await Run());
        await NothingCancelled();
    }

    [Fact]
    public async Task If_the_patient_acts_at_the_same_moment_nobody_is_told_it_was_cancelled()
    {
        Reminded(Store(Hour));
        _appointments.CancelAndReleaseSlotAsync(default!, default!, default, default).ReturnsForAnyArgs(CancelWriteResult.AlreadyInactive);
        Assert.Equal(0, (await Run()).AutoCancelled);
        await _notifications.DidNotReceiveWithAnyArgs().SendAsync(default!, default, default!, default!, default);
        await _waitlist.DidNotReceiveWithAnyArgs().AllocateFreedSlotAsync(default!);
    }

    [Fact]
    public async Task A_failed_notification_does_not_undo_the_cancellation()
    {
        Reminded(Store(Hour));
        _notifications.SendAsync(default!, default, default!, default!, default).ThrowsAsyncForAnyArgs(new TimeoutException());
        Assert.Equal(1, (await Run()).AutoCancelled);
        await _waitlist.Received(1).AllocateFreedSlotAsync(SlotId);
    }

    [Fact]
    public async Task While_a_doctor_leave_decision_is_open_nothing_is_sent_or_cancelled()
    {
        var soon = Store(Hour);
        Reminded(soon);
        var later = Store(5 * Hour, id: OtherAppointmentId);
        _leave.HasOpenCaseAsync(soon.Id!, soon.StartUtc).Returns(true);
        _leave.HasOpenCaseAsync(later.Id!, later.StartUtc).Returns(true);
        Assert.Equal(new ReminderRun(0, 0), await Run());
        await NothingCancelled();
    }

    // ------------------------------------------------------------------ rule 6: closing

    [Theory]
    [InlineData(AppointmentStatus.Cancelled, ReminderStatus.Cancelled)]
    [InlineData(AppointmentStatus.NoShow, ReminderStatus.Cancelled)]
    [InlineData(AppointmentStatus.CheckedIn, ReminderStatus.Confirmed)]
    public async Task A_reminder_is_closed_when_its_appointment_changes(AppointmentStatus status, ReminderStatus expected)
    {
        Reminded(Store(5 * Hour, status));
        await Run();
        await _reminders.Received(1).CloseAsync("r-" + AppointmentId, expected, Sample.Now);
    }
}
