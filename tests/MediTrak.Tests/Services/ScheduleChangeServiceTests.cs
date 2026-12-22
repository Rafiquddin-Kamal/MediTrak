using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MediTrack.Tests.Services;

/// <summary>Removing a day or a weekly schedule: slots close, bookings are cancelled, patients are notified. Sample.Now = 16:00 Dhaka, 10 March.</summary>
public class ScheduleChangeServiceTests
{
    private const string TemplateId = "64b0000000000000000000b1";

    private readonly ISlotRepository _slots = Substitute.For<ISlotRepository>();
    private readonly IAppointmentRepository _appointments = Substitute.For<IAppointmentRepository>();
    private readonly IAvailabilityTemplateRepository _templates = Substitute.For<IAvailabilityTemplateRepository>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IWaitlistService _waitlist = Substitute.For<IWaitlistService>();
    private readonly ScheduleChangeService _service;

    // 12 March in Dhaka runs from 11 March 18:00 UTC to 12 March 18:00 UTC.
    private static readonly DateOnly March12 = new(2026, 3, 12);
    private static readonly DateTime March12StartUtc = new(2026, 3, 11, 18, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime March12EndUtc = new(2026, 3, 12, 18, 0, 0, DateTimeKind.Utc);

    public ScheduleChangeServiceTests()
    {
        _service = new ScheduleChangeService(_slots, _appointments, _templates, _notifications, _waitlist,
            new ClinicTime("Asia/Dhaka"), new FixedClock(Sample.Now), NullLogger<ScheduleChangeService>.Instance);
        _appointments.CancelAndReleaseSlotAsync(default!, default!, default, default).ReturnsForAnyArgs(CancelWriteResult.Cancelled);
        _appointments.GetActiveForDoctorAsync(default!, default, default).ReturnsForAnyArgs([]);
        _appointments.GetActiveBySlotIdsAsync(default!).ReturnsForAnyArgs([]);
        _slots.GetFromTemplateAsync(default!, default).ReturnsForAnyArgs([]);
    }

    private static Appointment Booking(string id, string patientId, DateTime startUtc) => new()
    {
        Id = id, SlotId = id.Replace("d", "c"), PatientId = patientId, PatientName = "Pat", DoctorId = Sample.DoctorId,
        DoctorName = "Dr. One", HospitalName = "Demo Hospital", StartUtc = startUtc, EndUtc = startUtc.AddMinutes(30), IsActive = true
    };

    // ------------------------------------------------------------------ remove a day

    [Fact]
    public async Task Removing_a_day_closes_free_slots_cancels_bookings_and_notifies_each_patient()
    {
        var first = Booking("64b0000000000000000000d1", Sample.PatientId, March12StartUtc.AddHours(15));
        var second = Booking("64b0000000000000000000d2", Sample.OtherPatientId, March12StartUtc.AddHours(16));
        _slots.BlockUnbookedAsync(Sample.DoctorId, March12StartUtc.AddTicks(-1), March12EndUtc).Returns(5);
        _appointments.GetActiveForDoctorAsync(Sample.DoctorId, March12StartUtc.AddTicks(-1), March12EndUtc).Returns([first, second]);

        var result = await _service.RemoveDayAsync(Sample.Doctor, March12);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(2, result.CancelledCount);
        Assert.Equal(5, result.ClosedSlotCount);
        Assert.Contains("Thursday, 12 Mar 2026", result.Message);
        await _waitlist.Received(1).CloseDayAsync(Sample.DoctorId, "2026-03-12", Arg.Any<string>());   // F5
        await _appointments.Received(1).CancelAndReleaseSlotAsync(first,
            Arg.Is<string>(r => r.Contains("Dr. One") && r.Contains("Thursday, 12 Mar 2026")), SlotRelease.Block, Sample.Now);
        await _appointments.Received(1).CancelAndReleaseSlotAsync(second, Arg.Any<string>(), SlotRelease.Block, Sample.Now);
        await _notifications.Received(1).SendAsync(Sample.PatientId, NotificationCategory.Appointment, AppointmentNotices.CancelledTitle,
            Arg.Is<string>(m => m.Contains("has been cancelled") && m.Contains("12 Mar 2026")), "/Appointment/Book");
        await _notifications.Received(1).SendAsync(Sample.OtherPatientId, NotificationCategory.Appointment, AppointmentNotices.CancelledTitle,
            Arg.Any<string>(), "/Appointment/Book");
    }

    [Fact]
    public async Task Removing_a_day_does_not_cancel_patients_who_have_checked_in_or_started_consultation()
    {
        var checkedIn = Booking("64b0000000000000000000d1", Sample.PatientId, March12StartUtc.AddHours(15));
        checkedIn.Status = AppointmentStatus.CheckedIn;
        var consulting = Booking("64b0000000000000000000d2", Sample.OtherPatientId, March12StartUtc.AddHours(16));
        consulting.Status = AppointmentStatus.InConsultation;
        var booked = Booking("64b0000000000000000000d3", Sample.UnknownId, March12StartUtc.AddHours(17));
        _appointments.GetActiveForDoctorAsync(Sample.DoctorId, March12StartUtc.AddTicks(-1), March12EndUtc)
            .Returns([checkedIn, consulting, booked]);

        var result = await _service.RemoveDayAsync(Sample.Doctor, March12);

        Assert.Equal(1, result.CancelledCount);
        await _appointments.DidNotReceive().CancelAndReleaseSlotAsync(checkedIn, Arg.Any<string>(), Arg.Any<SlotRelease>(), Arg.Any<DateTime>());
        await _appointments.DidNotReceive().CancelAndReleaseSlotAsync(consulting, Arg.Any<string>(), Arg.Any<SlotRelease>(), Arg.Any<DateTime>());
        await _appointments.Received(1).CancelAndReleaseSlotAsync(booked, Arg.Any<string>(), SlotRelease.Block, Sample.Now);
    }

    [Fact]
    public async Task Free_slots_are_closed_before_bookings_are_read_so_nobody_can_book_in_between()
    {
        await _service.RemoveDayAsync(Sample.Doctor, March12);
        Received.InOrder(() =>
        {
            _slots.BlockUnbookedAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<DateTime>());
            _appointments.GetActiveForDoctorAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<DateTime>());
        });
    }

    [Fact]
    public async Task Removing_today_leaves_slots_that_have_already_started()
    {
        var today = new DateOnly(2026, 3, 10);
        await _service.RemoveDayAsync(Sample.Doctor, today);
        await _slots.Received(1).BlockUnbookedAsync(Sample.DoctorId, Sample.Now, new DateTime(2026, 3, 10, 18, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public async Task A_day_in_the_past_cannot_be_removed()
    {
        var result = await _service.RemoveDayAsync(Sample.Doctor, new DateOnly(2026, 3, 9));
        Assert.Equal(ScheduleChangeOutcome.Invalid, result.Outcome);
        await _slots.DidNotReceiveWithAnyArgs().BlockUnbookedAsync(default!, default, default);
    }

    [Theory]
    [InlineData(Role.Patient), InlineData(Role.Receptionist), InlineData(Role.Admin), InlineData(Role.Pharmacist)]
    public async Task Only_doctors_change_their_schedule(Role role)
    {
        Assert.Equal(ScheduleChangeOutcome.AccessDenied, (await _service.RemoveDayAsync(Sample.ActorWith(role), March12)).Outcome);
        Assert.Equal(ScheduleChangeOutcome.AccessDenied, (await _service.RemoveWeeklyScheduleAsync(Sample.ActorWith(role), TemplateId)).Outcome);
        Assert.Equal(AppointmentOutcome.AccessDenied, (await _service.GetUpcomingDaysAsync(Sample.ActorWith(role))).Outcome);
        await _slots.DidNotReceiveWithAnyArgs().BlockUnbookedAsync(default!, default, default);
    }

    [Fact]
    public async Task A_booking_cancelled_meanwhile_is_not_counted_or_notified()
    {
        _appointments.GetActiveForDoctorAsync(default!, default, default).ReturnsForAnyArgs(
            [Booking("64b0000000000000000000d1", Sample.PatientId, March12StartUtc.AddHours(15))]);
        _appointments.CancelAndReleaseSlotAsync(default!, default!, default, default).ReturnsForAnyArgs(CancelWriteResult.AlreadyInactive);

        var result = await _service.RemoveDayAsync(Sample.Doctor, March12);

        Assert.Equal(0, result.CancelledCount);
        await _notifications.DidNotReceiveWithAnyArgs().SendAsync(default!, default, default!, default!, default);
    }

    [Fact]
    public async Task A_failed_notification_does_not_stop_the_other_cancellations()
    {
        _appointments.GetActiveForDoctorAsync(default!, default, default).ReturnsForAnyArgs(
        [
            Booking("64b0000000000000000000d1", Sample.PatientId, March12StartUtc.AddHours(15)),
            Booking("64b0000000000000000000d2", Sample.OtherPatientId, March12StartUtc.AddHours(16))
        ]);
        _notifications.SendAsync(Sample.PatientId, default, default!, default!, default).ThrowsAsyncForAnyArgs(new TimeoutException());

        Assert.Equal(2, (await _service.RemoveDayAsync(Sample.Doctor, March12)).CancelledCount);
    }

    [Fact]
    public async Task Without_transactions_the_day_is_closed_but_the_failure_is_reported()
    {
        _slots.BlockUnbookedAsync(default!, default, default).ReturnsForAnyArgs(3);
        _appointments.GetActiveForDoctorAsync(default!, default, default).ReturnsForAnyArgs(
            [Booking("64b0000000000000000000d1", Sample.PatientId, March12StartUtc.AddHours(15))]);
        _appointments.CancelAndReleaseSlotAsync(default!, default!, default, default).ReturnsForAnyArgs(CancelWriteResult.TransactionsUnsupported);

        var result = await _service.RemoveDayAsync(Sample.Doctor, March12);

        Assert.Equal(ScheduleChangeOutcome.DatabaseUnavailable, result.Outcome);
        Assert.Equal(3, result.ClosedSlotCount);
        Assert.Contains("replica set", result.Message);
    }

    [Fact]
    public async Task Removing_an_empty_day_says_so()
    {
        var result = await _service.RemoveDayAsync(Sample.Doctor, March12);
        Assert.True(result.Succeeded);
        Assert.Contains("nothing left to remove", result.Message);
    }

    // ------------------------------------------------------------------ remove a weekly schedule

    private AvailabilityTemplate StoreTemplate(string doctorId = Sample.DoctorId)
    {
        var template = new AvailabilityTemplate
        {
            Id = TemplateId, DoctorId = doctorId, DayOfWeek = DayOfWeek.Thursday, StartTime = "09:00", EndTime = "13:00"
        };
        _templates.GetByIdAsync(TemplateId).Returns(template);
        return template;
    }

    [Fact]
    public async Task Removing_a_weekly_schedule_deletes_it_and_its_free_slots_and_cancels_its_bookings()
    {
        StoreTemplate();
        var booking = Booking("64b0000000000000000000d1", Sample.PatientId, Sample.Now.AddDays(2));
        _slots.DeleteUnbookedFromTemplateAsync(TemplateId, Sample.Now).Returns(7);
        _slots.GetFromTemplateAsync(TemplateId, Sample.Now).Returns([new Slot { Id = booking.SlotId, Status = SlotStatus.Booked }]);
        _appointments.GetActiveBySlotIdsAsync(Arg.Is<IEnumerable<string>>(ids => ids.Single() == booking.SlotId)).Returns([booking]);

        var result = await _service.RemoveWeeklyScheduleAsync(Sample.Doctor, TemplateId);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(7, result.ClosedSlotCount);
        Assert.Equal(1, result.CancelledCount);
        await _templates.Received(1).DeleteAsync(TemplateId, Sample.DoctorId);
        await _waitlist.Received(1).ReturnRemovedOffersAsync(Sample.DoctorId);   // F5
        await _appointments.Received(1).CancelAndReleaseSlotAsync(booking,
            Arg.Is<string>(r => r.Contains("Thursday 09:00–13:00")), SlotRelease.Delete, Sample.Now);
        await _notifications.Received(1).SendAsync(Sample.PatientId, NotificationCategory.Appointment, AppointmentNotices.CancelledTitle,
            Arg.Any<string>(), "/Appointment/Book");
    }

    [Fact]
    public async Task Template_is_deleted_before_its_slots_so_it_cannot_be_regenerated_meanwhile()
    {
        StoreTemplate();
        await _service.RemoveWeeklyScheduleAsync(Sample.Doctor, TemplateId);
        Received.InOrder(() =>
        {
            _templates.DeleteAsync(TemplateId, Sample.DoctorId);
            _slots.DeleteUnbookedFromTemplateAsync(TemplateId, Sample.Now);
        });
    }

    [Theory]
    [InlineData("not-an-id"), InlineData(Sample.UnknownId)]
    public async Task Unknown_weekly_schedule_is_not_found(string templateId)
    {
        StoreTemplate();
        Assert.Equal(ScheduleChangeOutcome.NotFound, (await _service.RemoveWeeklyScheduleAsync(Sample.Doctor, templateId)).Outcome);
    }

    [Fact]
    public async Task Another_doctors_weekly_schedule_cannot_be_removed()
    {
        StoreTemplate(Sample.OtherDoctorId);
        Assert.Equal(ScheduleChangeOutcome.NotFound, (await _service.RemoveWeeklyScheduleAsync(Sample.Doctor, TemplateId)).Outcome);
        await _templates.DidNotReceiveWithAnyArgs().DeleteAsync(default!, default!);
    }

    [Fact]
    public async Task Past_bookings_of_the_schedule_are_left_alone()
    {
        StoreTemplate();
        _slots.GetFromTemplateAsync(TemplateId, Sample.Now).Returns([new Slot { Id = "64b0000000000000000000c1" }]);
        _appointments.GetActiveBySlotIdsAsync(default!).ReturnsForAnyArgs(
            [Booking("64b0000000000000000000d1", Sample.PatientId, Sample.Now.AddMinutes(-5))]);

        Assert.Equal(0, (await _service.RemoveWeeklyScheduleAsync(Sample.Doctor, TemplateId)).CancelledCount);
        await _appointments.DidNotReceiveWithAnyArgs().CancelAndReleaseSlotAsync(default!, default!, default, default);
    }

    // ------------------------------------------------------------------ upcoming days

    [Fact]
    public async Task Upcoming_days_are_grouped_by_Dhaka_day_with_counts()
    {
        Slot At(DateTime startUtc, SlotStatus status) => new() { StartUtc = startUtc, EndUtc = startUtc.AddMinutes(30), Status = status };
        _slots.GetOverlappingAsync(Sample.DoctorId, Sample.Now, Sample.Now.AddDays(AppointmentService.BookingWindowDays)).Returns(
        [
            At(Sample.Now.AddMinutes(-10), SlotStatus.Open),              // already started: left out
            At(Sample.Now.AddHours(1), SlotStatus.Open),                  // 17:00 on the 10th
            At(Sample.Now.AddHours(1.5), SlotStatus.Booked),
            At(March12StartUtc.AddHours(15), SlotStatus.Blocked),         // the 12th was removed
            At(March12StartUtc.AddHours(16), SlotStatus.Blocked)
        ]);

        var days = (await _service.GetUpcomingDaysAsync(Sample.Doctor)).Value!;

        Assert.Equal([new ScheduleDay(new DateOnly(2026, 3, 10), 1, 1, 0), new ScheduleDay(March12, 0, 0, 2)], days);
        Assert.False(days[0].IsRemoved);
        Assert.True(days[1].IsRemoved);
    }
}
