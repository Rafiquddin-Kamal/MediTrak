using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace MediTrack.Tests.Services;

public sealed class DoctorLeaveServiceTests
{
    private readonly ISlotRepository _slots = Substitute.For<ISlotRepository>();
    private readonly IAppointmentRepository _appointments = Substitute.For<IAppointmentRepository>();
    private readonly IAvailabilityTemplateRepository _templates = Substitute.For<IAvailabilityTemplateRepository>();
    private readonly IDoctorLeaveRepository _cases = Substitute.For<IDoctorLeaveRepository>();
    private readonly IAppointmentService _booking = Substitute.For<IAppointmentService>();
    private readonly IWaitlistService _waitlist = Substitute.For<IWaitlistService>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IHospitalRepository _hospitals = Substitute.For<IHospitalRepository>();
    private readonly FixedClock _clock = new(Sample.Now);
    private readonly DoctorLeaveService _service;

    public DoctorLeaveServiceTests() => _service = new DoctorLeaveService(_slots, _appointments, _templates, _cases,
        _booking, _waitlist, _users, _notifications, _hospitals, new ClinicTime("Asia/Dhaka"), _clock,
        NullLogger<DoctorLeaveService>.Instance);

    [Theory]
    [InlineData(Role.Patient)]
    [InlineData(Role.Receptionist)]
    [InlineData(Role.Admin)]
    [InlineData(Role.Pharmacist)]
    public async Task Only_doctors_can_report_leave(Role role)
    {
        var result = await _service.StartDayAsync(Sample.ActorWith(role), new DateOnly(2026, 3, 12));
        Assert.False(result.Succeeded);
        await _slots.DidNotReceiveWithAnyArgs().BlockUnbookedAsync(default!, default, default);
    }

    [Fact]
    public async Task Past_leave_date_is_rejected_before_slots_change()
    {
        var result = await _service.StartDayAsync(Sample.Doctor, new DateOnly(2026, 3, 9));
        Assert.False(result.Succeeded);
        Assert.Contains("booking window", result.Message, StringComparison.OrdinalIgnoreCase);
        await _slots.DidNotReceiveWithAnyArgs().BlockUnbookedAsync(default!, default, default);
    }

    [Fact]
    public async Task Partial_day_leave_blocks_overlapping_slots_and_finds_overlapping_bookings()
    {
        var start = new DateTime(2026, 3, 12, 11, 0, 0);
        var end = new DateTime(2026, 3, 12, 13, 0, 0);
        _slots.BlockUnbookedOverlappingAsync(Sample.DoctorId, Arg.Any<DateTime>(), Arg.Any<DateTime>(), Sample.Now).Returns(2);
        _appointments.GetActiveOverlappingForDoctorAsync(Sample.DoctorId, Arg.Any<DateTime>(), Arg.Any<DateTime>(), Sample.Now).Returns([]);

        var result = await _service.StartPeriodAsync(Sample.Doctor, start, end);

        Assert.True(result.Succeeded);
        Assert.Equal(2, result.ClosedSlots);
        await _slots.Received(1).BlockUnbookedOverlappingAsync(Sample.DoctorId,
            new DateTime(2026, 3, 12, 5, 0, 0, DateTimeKind.Utc), new DateTime(2026, 3, 12, 7, 0, 0, DateTimeKind.Utc), Sample.Now);
        await _appointments.Received(1).GetActiveOverlappingForDoctorAsync(Sample.DoctorId,
            new DateTime(2026, 3, 12, 5, 0, 0, DateTimeKind.Utc), new DateTime(2026, 3, 12, 7, 0, 0, DateTimeKind.Utc), Sample.Now);
    }

    [Fact]
    public async Task Patient_cannot_view_another_patients_leave_cases()
    {
        Assert.Empty(await _service.GetPatientCasesAsync(Sample.ActorWith(Role.Doctor)));
        await _cases.DidNotReceiveWithAnyArgs().GetForPatientAsync(default!);
    }

    [Fact]
    public async Task Only_admin_can_read_escalated_cases()
    {
        Assert.Empty(await _service.GetEscalatedCasesAsync(Sample.Patient));
        await _cases.DidNotReceiveWithAnyArgs().GetEscalatedAsync();
    }

    [Fact]
    public async Task Patient_choice_uses_the_doctor_leave_cutoff_override_and_resolves_case()
    {
        const string caseId = "64b0000000000000000000a1";
        const string appointmentId = "64b0000000000000000000a2";
        const string slotId = "64b0000000000000000000a3";
        var item = new DoctorLeaveCase { Id = caseId, AppointmentId = appointmentId, PatientId = Sample.PatientId,
            OriginalStartUtc = Sample.Now.AddHours(4), AlternativeSlotIds = [slotId], Status = DoctorLeaveCaseStatus.Pending };
        _cases.GetByIdAsync(caseId).Returns(item);
        _appointments.GetByIdAsync(appointmentId).Returns(new Appointment { Id = appointmentId, PatientId = Sample.PatientId,
            StartUtc = item.OriginalStartUtc, IsActive = true, Status = AppointmentStatus.Booked });
        _booking.RescheduleForDoctorLeaveAsync(Sample.Patient, appointmentId, slotId)
            .Returns(AppointmentResult<Appointment>.Ok(new Appointment { Id = appointmentId }));
        _cases.ResolveAsync(caseId, DoctorLeaveCaseStatus.Rescheduled, Sample.Now).Returns(true);

        var result = await _service.ChooseAlternativeAsync(Sample.Patient, caseId, slotId);

        Assert.True(result.Succeeded);
        await _booking.Received(1).RescheduleForDoctorLeaveAsync(Sample.Patient, appointmentId, slotId);
        await _cases.Received(1).ResolveAsync(caseId, DoctorLeaveCaseStatus.Rescheduled, Sample.Now);
    }

    [Fact]
    public async Task Patient_leave_cancellation_does_not_record_a_late_cancellation_strike()
    {
        const string caseId = "64b0000000000000000000a1";
        const string appointmentId = "64b0000000000000000000a2";
        var item = new DoctorLeaveCase { Id = caseId, AppointmentId = appointmentId, PatientId = Sample.PatientId,
            Status = DoctorLeaveCaseStatus.Pending };
        var appointment = new Appointment { Id = appointmentId, PatientId = Sample.PatientId, DoctorId = Sample.DoctorId,
            SlotId = "64b0000000000000000000a3", IsActive = true, Status = AppointmentStatus.Booked };
        _cases.GetByIdAsync(caseId).Returns(item);
        _appointments.GetByIdAsync(appointmentId).Returns(appointment);
        _appointments.CancelAndReleaseSlotAsync(appointment, Arg.Any<string>(), SlotRelease.Block, Sample.Now)
            .Returns(CancelWriteResult.Cancelled);
        _notifications.SendAsync(Arg.Any<string>(), Arg.Any<NotificationCategory>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>())
            .Returns(Task.FromResult<Notification?>(null));
        _cases.ResolveAsync(caseId, DoctorLeaveCaseStatus.Cancelled, Sample.Now).Returns(true);

        var result = await _service.CancelAffectedAppointmentAsync(Sample.Patient, caseId);

        Assert.True(result.Succeeded);
        await _appointments.Received(1).CancelAndReleaseSlotAsync(appointment, Arg.Any<string>(), SlotRelease.Block, Sample.Now);
        await _cases.Received(1).ResolveAsync(caseId, DoctorLeaveCaseStatus.Cancelled, Sample.Now);
    }

    [Fact]
    public async Task Escalation_is_conditional_and_notifies_admins_after_24_hours()
    {
        var item = new DoctorLeaveCase { Id = "64b0000000000000000000a1", AppointmentId = "64b0000000000000000000a2",
            PatientId = Sample.PatientId, DoctorId = Sample.DoctorId, DeadlineUtc = Sample.Now.AddHours(-1) };
        _cases.GetOverdueAsync(Sample.Now).Returns([item]);
        _appointments.GetByIdAsync(item.AppointmentId).Returns(new Appointment { Id = item.AppointmentId,
            IsActive = true, Status = AppointmentStatus.Booked, StartUtc = item.OriginalStartUtc });
        _cases.TryEscalateAsync(item.Id, Sample.Now).Returns(true);
        _users.SearchByRoleAsync(Role.Admin, null, 200).Returns([new User { Id = Sample.UnknownId, Name = "Admin", Role = Role.Admin }]);
        _notifications.SendAsync(Arg.Any<string>(), Arg.Any<NotificationCategory>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>())
            .Returns(new Notification());

        var count = await _service.EscalateOverdueAsync();

        Assert.Equal(1, count);
        await _cases.Received(1).TryEscalateAsync(item.Id, Sample.Now);
        await _notifications.Received(1).SendAsync(Sample.UnknownId, NotificationCategory.Appointment,
            "Unresolved doctor leave requires attention", Arg.Any<string>(), "/DoctorLeave/Admin");
    }
}
