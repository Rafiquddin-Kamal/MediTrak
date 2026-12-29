using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MediTrack.Tests.Services;

/// <summary>F5 – the real WaitlistService and BookingRules with substitute repositories. Sample.Now = 16:00 Dhaka, 10 March.</summary>
public class WaitlistServiceTests
{
    private const string SlotId = "64b0000000000000000000c1";
    private const string HospitalId = "64b000000000000000000021";
    private const string EntryId = "64b0000000000000000000f1";
    private const string OtherEntryId = "64b0000000000000000000f2";
    private const string Day = "2026-03-11";
    private static readonly DateTime SlotStart = Sample.Now.AddHours(20);   // 12:00 Dhaka, 11 March
    private static readonly RecordActor OtherPatient = new(Sample.OtherPatientId, "Other", Role.Patient);

    private readonly IWaitlistRepository _waitlist = Substitute.For<IWaitlistRepository>();
    private readonly ISlotRepository _slots = Substitute.For<ISlotRepository>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IDoctorProfileRepository _doctors = Substitute.For<IDoctorProfileRepository>();
    private readonly IPatientProfileRepository _patients = Substitute.For<IPatientProfileRepository>();
    private readonly IHospitalRepository _hospitals = Substitute.For<IHospitalRepository>();
    private readonly IAppointmentRepository _appointments = Substitute.For<IAppointmentRepository>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly FixedClock _clock = new(Sample.Now);
    private readonly WaitlistService _service;

    public WaitlistServiceTests()
    {
        var clinic = new ClinicTime("Asia/Dhaka");
        _service = new WaitlistService(_waitlist, _slots, _users, _appointments,
            new BookingRules(_users, _doctors, _patients, _hospitals, _appointments, clinic),
            _notifications, clinic, _clock, NullLogger<WaitlistService>.Instance);

        _users.GetByIdAsync(Sample.PatientId).Returns(Sample.PatientUser());
        _users.GetByIdAsync(Sample.OtherPatientId).Returns(Sample.PatientUser(Sample.OtherPatientId));
        _users.GetByIdAsync(Sample.DoctorId).Returns(new User { Id = Sample.DoctorId, Name = "Dr. One", Role = Role.Doctor, IsActive = true });
        SetDoctor(DoctorVerificationStatus.Approved);
        _patients.GetByUserIdAsync(default!).ReturnsForAnyArgs((PatientProfile?)null);
        _hospitals.GetByIdAsync(HospitalId).Returns(new Hospital { Id = HospitalId, Name = "Demo Hospital" });
        _waitlist.GetOfferForSlotAsync(default!).ReturnsForAnyArgs((WaitlistEntry?)null);
        _waitlist.GetWaitingAsync(default!, default!).ReturnsForAnyArgs([]);
        _waitlist.GetOfferedAsync(default).ReturnsForAnyArgs([]);
        _waitlist.AddAsync(default!).ReturnsForAnyArgs(true);
        _waitlist.TryEndAsync(default!, default, default).ReturnsForAnyArgs(true);
        _waitlist.ReturnToWaitingAsync(default!, default).ReturnsForAnyArgs(true);
        _waitlist.OfferAsync(default!, default!, default!, default, default).ReturnsForAnyArgs(WaitlistOfferResult.Offered);
        _waitlist.AcceptAsync(default!, default!, default).ReturnsForAnyArgs(BookingWriteResult.Booked);
        _slots.GetLapsedHoldsAsync(default).ReturnsForAnyArgs([]);
        _slots.ReopenHeldAsync(default!, default).ReturnsForAnyArgs(true);
        _slots.EndHoldAsync(default!, default, default).ReturnsForAnyArgs(true);
        DaySlots(SlotStatus.Booked);
    }

    // ------------------------------------------------------------------ helpers

    private void SetDoctor(DoctorVerificationStatus status) => _doctors.GetByUserIdAsync(Sample.DoctorId)
        .Returns(new DoctorProfile { Id = Sample.DoctorId, Specialty = "X", LicenceNumber = "L", VerificationStatus = status });

    private void Block(string patientId, DateTime until) =>
        _patients.GetByUserIdAsync(patientId).Returns(new PatientProfile { Id = patientId, BlockedUntil = until });

    private void DaySlots(params SlotStatus[] statuses) => _slots.GetVisibleForDoctorAsync(default!, default, default)
        .ReturnsForAnyArgs(statuses.Select(s => new Slot { Id = SlotId, DoctorId = Sample.DoctorId, StartUtc = SlotStart, Status = s }).ToList());

    private Slot HeldSlot(DateTime heldUntil, DateTime? start = null)
    {
        var begin = start ?? SlotStart;
        var slot = new Slot { Id = SlotId, DoctorId = Sample.DoctorId, HospitalId = HospitalId, StartUtc = begin,
            EndUtc = begin.AddMinutes(30), Status = SlotStatus.Held, HeldUntil = heldUntil };
        _slots.GetByIdAsync(SlotId).Returns(slot);
        return slot;
    }

    private static WaitlistEntry Entry(string id = EntryId, string patientId = Sample.PatientId) => new()
    { Id = id, PatientId = patientId, DoctorId = Sample.DoctorId, DoctorName = "Dr. One", ClinicDate = Day, JoinedAt = Sample.Now.AddHours(-1) };

    /// <summary>An offer made at Sample.Now, with its held slot.</summary>
    private WaitlistEntry Offered()
    {
        var entry = Entry();
        entry.Status = WaitlistStatus.Offered;
        entry.OfferedSlotId = SlotId;
        entry.OfferStartUtc = SlotStart;
        entry.OfferExpiresAt = Sample.Now.AddMinutes(15);
        _waitlist.GetByIdAsync(EntryId).Returns(entry);
        HeldSlot(entry.OfferExpiresAt.Value);
        return entry;
    }

    private void InLine(params WaitlistEntry[] entries) => _waitlist.GetWaitingAsync(Sample.DoctorId, Day).Returns([.. entries]);

    private Task NoOffers() => _waitlist.DidNotReceiveWithAnyArgs().OfferAsync(default!, default!, default!, default, default);

    private Task Told(string userId, string title) => _notifications.Received(1)
        .SendAsync(userId, NotificationCategory.Appointment, title, Arg.Any<string>(), Arg.Any<string?>());

    private async Task JoinRefused(AppointmentOutcome expected, string day = Day)
    {
        var result = await _service.JoinAsync(Sample.Patient, Sample.DoctorId, day);
        Assert.Equal(expected, result.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
        await _waitlist.DidNotReceiveWithAnyArgs().AddAsync(default!);
    }

    // ------------------------------------------------------------------ joining

    [Theory]
    [InlineData(SlotStatus.Booked), InlineData(SlotStatus.Held)]
    public async Task Patient_joins_a_day_without_open_slots(SlotStatus status)
    {
        DaySlots(status);
        var result = await _service.JoinAsync(Sample.Patient, Sample.DoctorId, Day);

        Assert.True(result.Succeeded, result.Message);
        await _waitlist.Received(1).AddAsync(Arg.Is<WaitlistEntry>(e => e.PatientId == Sample.PatientId && e.ClinicDate == Day &&
            e.Status == WaitlistStatus.Waiting && e.IsActive && e.JoinedAt == Sample.Now && e.DoctorName == "Dr. One"));
        // 11 March in Dhaka is 10 March 18:00 to 11 March 18:00 UTC.
        await _slots.Received().GetVisibleForDoctorAsync(Sample.DoctorId,
            new DateTime(2026, 3, 10, 18, 0, 0, DateTimeKind.Utc).AddTicks(-1), new DateTime(2026, 3, 11, 18, 0, 0, DateTimeKind.Utc));
    }

    [Theory]
    [InlineData("2026-03-10"), InlineData("2026-03-24")]
    public async Task First_and_last_day_of_the_window_can_be_joined(string day) =>
        Assert.True((await _service.JoinAsync(Sample.Patient, Sample.DoctorId, day)).Succeeded);

    [Theory]
    [InlineData("2026-03-09"), InlineData("2026-03-25"), InlineData("11/03/2026"), InlineData("")]
    public Task Days_outside_the_window_or_malformed_are_refused(string day) => JoinRefused(AppointmentOutcome.Invalid, day);

    [Fact]
    public Task Joining_is_refused_while_a_slot_is_open()
    {
        DaySlots(SlotStatus.Booked, SlotStatus.Open);
        return JoinRefused(AppointmentOutcome.Invalid);
    }

    [Fact]
    public Task Joining_is_refused_when_the_doctor_has_no_slots_that_day()
    {
        DaySlots();
        return JoinRefused(AppointmentOutcome.Invalid);
    }

    [Fact]
    public Task Joining_is_refused_with_an_appointment_that_day()
    {
        _appointments.HasActiveOnDayAsync(Sample.PatientId, Sample.DoctorId, Day).Returns(true);
        return JoinRefused(AppointmentOutcome.AlreadyBookedThatDay);
    }

    [Fact]
    public Task A_blocked_patient_cannot_join()
    {
        Block(Sample.PatientId, Sample.Now.AddSeconds(1));
        return JoinRefused(AppointmentOutcome.PatientBlocked);
    }

    [Fact]
    public Task An_unapproved_doctor_has_no_waitlist()
    {
        SetDoctor(DoctorVerificationStatus.Suspended);
        return JoinRefused(AppointmentOutcome.DoctorNotApproved);
    }

    [Fact]
    public async Task Joining_twice_is_refused()
    {
        _waitlist.AddAsync(default!).ReturnsForAnyArgs(false);
        Assert.Equal(AppointmentOutcome.AlreadyOnWaitlist, (await _service.JoinAsync(Sample.Patient, Sample.DoctorId, Day)).Outcome);
    }

    [Fact]
    public async Task A_slot_opening_while_joining_sends_the_patient_to_book_it()
    {
        List<Slot> full = [new() { Status = SlotStatus.Booked }], open = [new() { Status = SlotStatus.Open }];
        _slots.GetVisibleForDoctorAsync(default!, default, default).ReturnsForAnyArgs(full, open);

        Assert.Equal(AppointmentOutcome.Invalid, (await _service.JoinAsync(Sample.Patient, Sample.DoctorId, Day)).Outcome);
        await _waitlist.Received(1).TryEndAsync(Arg.Any<WaitlistEntry>(), WaitlistStatus.Left, Sample.Now);
    }

    [Theory]
    [InlineData(Role.Doctor), InlineData(Role.Receptionist), InlineData(Role.Pharmacist), InlineData(Role.Admin)]
    public async Task Only_patients_use_the_waitlist(Role role)
    {
        var actor = Sample.ActorWith(role);
        Assert.Equal(AppointmentOutcome.AccessDenied, (await _service.JoinAsync(actor, Sample.DoctorId, Day)).Outcome);
        Assert.Equal(AppointmentOutcome.AccessDenied, (await _service.GetMineAsync(actor)).Outcome);
        Assert.Equal(AppointmentOutcome.AccessDenied, (await _service.AcceptAsync(actor, EntryId)).Outcome);
        Assert.Equal(AppointmentOutcome.AccessDenied, (await _service.LeaveAsync(actor, EntryId)).Outcome);
    }

    // ------------------------------------------------------------------ offering

    [Fact]
    public async Task A_freed_slot_is_offered_to_the_first_in_line_for_15_minutes()
    {
        var slot = HeldSlot(Sample.Now);
        InLine(Entry(), Entry(OtherEntryId, Sample.OtherPatientId));

        await _service.AllocateFreedSlotAsync(SlotId);

        await _waitlist.Received(1).OfferAsync(EntryId, slot, "Demo Hospital", Sample.Now.AddMinutes(15), Sample.Now);
        await _waitlist.DidNotReceive().OfferAsync(OtherEntryId, Arg.Any<Slot>(), Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<DateTime>());
        await Told(Sample.PatientId, "Waitlist: a slot is available");
        await _slots.DidNotReceiveWithAnyArgs().ReopenHeldAsync(default!, default);
    }

    [Fact]
    public async Task An_empty_waitlist_reopens_the_slot()
    {
        HeldSlot(Sample.Now);
        await _service.AllocateFreedSlotAsync(SlotId);
        await _slots.Received(1).ReopenHeldAsync(SlotId, Sample.Now);
    }

    [Theory]
    [InlineData("blocked"), InlineData("overlap"), InlineData("same day"), InlineData("inactive")]
    public async Task A_patient_who_cannot_book_is_skipped_but_keeps_their_place(string why)
    {
        HeldSlot(Sample.Now);
        InLine(Entry(), Entry(OtherEntryId, Sample.OtherPatientId));
        switch (why)
        {
            case "blocked": Block(Sample.PatientId, Sample.Now.AddDays(1)); break;
            case "overlap": _appointments.HasActiveOverlapAsync(Sample.PatientId, SlotStart, SlotStart.AddMinutes(30)).Returns(true); break;
            case "same day": _appointments.HasActiveOnDayAsync(Sample.PatientId, Sample.DoctorId, Day).Returns(true); break;
            default:
                var user = Sample.PatientUser();
                user.IsActive = false;
                _users.GetByIdAsync(Sample.PatientId).Returns(user);
                break;
        }

        await _service.AllocateFreedSlotAsync(SlotId);

        await _waitlist.Received(1).OfferAsync(OtherEntryId, Arg.Any<Slot>(), Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<DateTime>());
        await _waitlist.DidNotReceive().OfferAsync(EntryId, Arg.Any<Slot>(), Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<DateTime>());
        await _waitlist.DidNotReceiveWithAnyArgs().TryEndAsync(default!, default, default);
    }

    [Fact]
    public async Task A_patient_who_left_meanwhile_is_passed_over()
    {
        HeldSlot(Sample.Now);
        InLine(Entry(), Entry(OtherEntryId, Sample.OtherPatientId));
        _waitlist.OfferAsync(EntryId, Arg.Any<Slot>(), Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<DateTime>()).Returns(WaitlistOfferResult.EntryUnavailable);

        await _service.AllocateFreedSlotAsync(SlotId);

        await Told(Sample.OtherPatientId, "Waitlist: a slot is available");
    }

    [Fact]
    public async Task A_slot_another_worker_already_offered_is_left_alone()
    {
        HeldSlot(Sample.Now);
        InLine(Entry(), Entry(OtherEntryId, Sample.OtherPatientId));
        _waitlist.OfferAsync(default!, default!, default!, default, default).ReturnsForAnyArgs(WaitlistOfferResult.SlotUnavailable);

        await _service.AllocateFreedSlotAsync(SlotId);

        await _waitlist.ReceivedWithAnyArgs(1).OfferAsync(default!, default!, default!, default, default);
        await _slots.DidNotReceiveWithAnyArgs().ReopenHeldAsync(default!, default);
        await _notifications.DidNotReceiveWithAnyArgs().SendAsync(default!, default, default!, default!, default);
    }

    [Fact]
    public async Task A_slot_starting_in_exactly_15_minutes_is_reopened_not_offered()
    {
        var start = Sample.Now.AddMinutes(15);
        HeldSlot(Sample.Now, start);
        _waitlist.GetWaitingAsync(default!, default!).ReturnsForAnyArgs([Entry()]);

        await _service.AllocateFreedSlotAsync(SlotId);

        await NoOffers();
        await _slots.Received(1).ReopenHeldAsync(SlotId, Sample.Now);
    }

    [Fact]
    public async Task A_slot_starting_just_after_the_hold_is_offered()
    {
        HeldSlot(Sample.Now, Sample.Now.AddMinutes(15).AddSeconds(1));
        _waitlist.GetWaitingAsync(default!, default!).ReturnsForAnyArgs([Entry()]);
        await _service.AllocateFreedSlotAsync(SlotId);
        await _waitlist.ReceivedWithAnyArgs(1).OfferAsync(default!, default!, default!, default, default);
    }

    [Theory]
    [InlineData(SlotStatus.Open), InlineData(SlotStatus.Booked), InlineData(SlotStatus.Blocked)]
    public async Task Only_held_slots_are_allocated(SlotStatus status)
    {
        HeldSlot(Sample.Now).Status = status;
        InLine(Entry());
        await _service.AllocateFreedSlotAsync(SlotId);
        await NoOffers();
        await _slots.DidNotReceiveWithAnyArgs().ReopenHeldAsync(default!, default);
    }

    [Fact]
    public async Task A_failure_while_allocating_never_reaches_the_caller()
    {
        _slots.GetByIdAsync(SlotId).ThrowsAsync(new InvalidOperationException());
        await _service.AllocateFreedSlotAsync(SlotId);
    }

    // ------------------------------------------------------------------ expiry and the worker pass

    [Fact]
    public async Task A_running_offer_is_not_touched_by_the_worker()
    {
        var entry = Offered();
        _slots.GetLapsedHoldsAsync(default).ReturnsForAnyArgs([new Slot { Id = SlotId }]);
        _waitlist.GetOfferForSlotAsync(SlotId).Returns(entry);
        _clock.Now = Sample.Now.AddMinutes(15).AddSeconds(-1);

        Assert.Equal(0, await _service.ProcessHoldsAsync(TestContext.Current.CancellationToken));
        await _waitlist.DidNotReceiveWithAnyArgs().TryEndAsync(default!, default, default);
        await NoOffers();
    }

    [Fact]
    public async Task A_lapsed_offer_expires_and_passes_to_the_next_patient()
    {
        var entry = Offered();
        _slots.GetLapsedHoldsAsync(default).ReturnsForAnyArgs([new Slot { Id = SlotId }]);
        _waitlist.GetOfferForSlotAsync(SlotId).Returns(entry);
        InLine(Entry(OtherEntryId, Sample.OtherPatientId));
        _clock.Now = Sample.Now.AddMinutes(15);

        Assert.Equal(1, await _service.ProcessHoldsAsync(TestContext.Current.CancellationToken));

        await _waitlist.Received(1).TryEndAsync(entry, WaitlistStatus.Expired, _clock.Now);
        await Told(Sample.PatientId, "Waitlist offer expired");
        await _waitlist.Received(1).OfferAsync(OtherEntryId, Arg.Any<Slot>(), "Demo Hospital", Sample.Now.AddMinutes(30), _clock.Now);
        await Told(Sample.OtherPatientId, "Waitlist: a slot is available");
    }

    [Fact]
    public async Task One_failing_slot_does_not_stop_the_worker_pass()
    {
        const string badId = "64b0000000000000000000c9";
        HeldSlot(Sample.Now);
        _slots.GetByIdAsync(badId).ThrowsAsync(new InvalidOperationException());
        _slots.GetLapsedHoldsAsync(default).ReturnsForAnyArgs([new Slot { Id = badId }, new Slot { Id = SlotId }]);

        Assert.Equal(1, await _service.ProcessHoldsAsync(TestContext.Current.CancellationToken));
        await _waitlist.Received(1).CloseWaitingBeforeAsync("2026-03-10", Sample.Now);
    }

    // ------------------------------------------------------------------ accepting

    [Theory]
    [InlineData(0), InlineData(14 * 60 + 59)]
    public async Task Accepting_in_time_books_the_slot(int seconds)
    {
        Offered();
        _clock.Now = Sample.Now.AddSeconds(seconds);

        var result = await _service.AcceptAsync(Sample.Patient, EntryId);

        Assert.True(result.Succeeded, result.Message);
        await _waitlist.Received(1).AcceptAsync(EntryId, Arg.Is<Appointment>(a => a.SlotId == SlotId && a.PatientId == Sample.PatientId &&
            a.ClinicDate == Day && a.Status == AppointmentStatus.Booked && a.IsActive && a.BookedByRole == Role.Patient &&
            a.HospitalName == "Demo Hospital"), _clock.Now);
        await Told(Sample.PatientId, "Appointment booked");
        await Told(Sample.DoctorId, "New appointment");
    }

    [Fact]   // F14
    public async Task Accepting_a_slot_less_than_three_hours_ahead_is_already_confirmed()
    {
        Offered();
        var start = Sample.Now.AddHours(2);
        _slots.GetByIdAsync(SlotId).Returns(new Slot { Id = SlotId, DoctorId = Sample.DoctorId, HospitalId = HospitalId, StartUtc = start,
            EndUtc = start.AddMinutes(30), Status = SlotStatus.Held, HeldUntil = Sample.Now.AddMinutes(15) });
        Assert.True((await _service.AcceptAsync(Sample.Patient, EntryId)).Succeeded);
        await _waitlist.Received(1).AcceptAsync(EntryId, Arg.Is<Appointment>(a => a.Status == AppointmentStatus.Confirmed), Sample.Now);
    }

    [Theory]
    [InlineData(15 * 60), InlineData(15 * 60 + 1)]
    public async Task Accepting_too_late_is_refused_even_if_the_worker_has_not_run(int seconds)
    {
        Offered();
        _clock.Now = Sample.Now.AddSeconds(seconds);

        Assert.Equal(AppointmentOutcome.OfferExpired, (await _service.AcceptAsync(Sample.Patient, EntryId)).Outcome);
        await _waitlist.DidNotReceiveWithAnyArgs().AcceptAsync(default!, default!, default);
    }

    [Theory]
    [InlineData(WaitlistStatus.Waiting), InlineData(WaitlistStatus.Accepted), InlineData(WaitlistStatus.Declined), InlineData(WaitlistStatus.Closed)]
    public async Task Only_an_offer_can_be_accepted(WaitlistStatus status)
    {
        Offered().Status = status;
        Assert.Equal(AppointmentOutcome.Invalid, (await _service.AcceptAsync(Sample.Patient, EntryId)).Outcome);
    }

    [Fact]
    public async Task Accepting_follows_the_booking_rules()
    {
        Offered();
        _appointments.HasActiveOverlapAsync(default!, default, default).ReturnsForAnyArgs(true);
        Assert.Equal(AppointmentOutcome.OverlappingBooking, (await _service.AcceptAsync(Sample.Patient, EntryId)).Outcome);
        _appointments.HasActiveOnDayAsync(default!, default!, default!).ReturnsForAnyArgs(true);
        Assert.Equal(AppointmentOutcome.AlreadyBookedThatDay, (await _service.AcceptAsync(Sample.Patient, EntryId)).Outcome);
        Block(Sample.PatientId, Sample.Now.AddDays(1));
        Assert.Equal(AppointmentOutcome.PatientBlocked, (await _service.AcceptAsync(Sample.Patient, EntryId)).Outcome);
        SetDoctor(DoctorVerificationStatus.Suspended);
        Assert.Equal(AppointmentOutcome.DoctorNotApproved, (await _service.AcceptAsync(Sample.Patient, EntryId)).Outcome);
        await _waitlist.DidNotReceiveWithAnyArgs().AcceptAsync(default!, default!, default);
    }

    [Theory]
    [InlineData(BookingWriteResult.SlotTaken, AppointmentOutcome.SlotUnavailable)]
    [InlineData(BookingWriteResult.DuplicateDay, AppointmentOutcome.AlreadyBookedThatDay)]
    [InlineData(BookingWriteResult.TransactionsUnsupported, AppointmentOutcome.DatabaseUnavailable)]
    public async Task A_refused_transaction_is_explained(BookingWriteResult written, AppointmentOutcome expected)
    {
        Offered();
        _waitlist.AcceptAsync(default!, default!, default).ReturnsForAnyArgs(written);
        Assert.Equal(expected, (await _service.AcceptAsync(Sample.Patient, EntryId)).Outcome);
        await _notifications.DidNotReceiveWithAnyArgs().SendAsync(default!, default, default!, default!, default);
    }

    [Fact]
    public async Task Another_patients_offer_cannot_be_accepted_or_declined()
    {
        Offered();
        Assert.Equal(AppointmentOutcome.AccessDenied, (await _service.AcceptAsync(OtherPatient, EntryId)).Outcome);
        Assert.Equal(AppointmentOutcome.AccessDenied, (await _service.LeaveAsync(OtherPatient, EntryId)).Outcome);
        await _waitlist.DidNotReceiveWithAnyArgs().TryEndAsync(default!, default, default);
    }

    [Theory]
    [InlineData("not-an-id"), InlineData(Sample.UnknownId)]
    public async Task An_unknown_entry_is_not_found(string id)
    {
        _waitlist.GetByIdAsync(Sample.UnknownId).Returns((WaitlistEntry?)null);
        Assert.Equal(AppointmentOutcome.NotFound, (await _service.AcceptAsync(Sample.Patient, id)).Outcome);
    }

    // ------------------------------------------------------------------ leaving, removed slots, own list

    [Fact]
    public async Task Declining_passes_the_slot_on_immediately()
    {
        var entry = Offered();
        _slots.EndHoldAsync(SlotId, entry.OfferExpiresAt!.Value, Sample.Now).Returns(_ => { HeldSlot(Sample.Now); return true; });
        InLine(Entry(OtherEntryId, Sample.OtherPatientId));

        Assert.True((await _service.LeaveAsync(Sample.Patient, EntryId)).Succeeded);

        await _waitlist.Received(1).TryEndAsync(entry, WaitlistStatus.Declined, Sample.Now);
        await _waitlist.Received(1).OfferAsync(OtherEntryId, Arg.Any<Slot>(), Arg.Any<string>(), Sample.Now.AddMinutes(15), Sample.Now);
    }

    [Fact]
    public async Task Leaving_the_line_touches_no_slot()
    {
        var entry = Entry();
        _waitlist.GetByIdAsync(EntryId).Returns(entry);
        Assert.True((await _service.LeaveAsync(Sample.Patient, EntryId)).Succeeded);
        await _waitlist.Received(1).TryEndAsync(entry, WaitlistStatus.Left, Sample.Now);
        await _slots.DidNotReceiveWithAnyArgs().EndHoldAsync(default!, default, default);
    }

    [Theory]
    [InlineData(null, 1), InlineData(SlotStatus.Blocked, 1), InlineData(SlotStatus.Held, 0)]
    public async Task Only_offers_of_removed_slots_return_to_the_line(SlotStatus? status, int returned)
    {
        var entry = Offered();
        _waitlist.GetOfferedAsync(Sample.DoctorId).Returns([entry]);
        _slots.GetByIdAsync(SlotId).Returns(status is null ? null : new Slot { Id = SlotId, Status = status.Value });

        await _service.ReturnRemovedOffersAsync(Sample.DoctorId);

        await _waitlist.Received(returned).ReturnToWaitingAsync(entry, Sample.Now);
    }

    [Fact]
    public async Task Closing_a_day_ends_and_tells_everyone_on_it()
    {
        _waitlist.GetActiveForDayAsync(Sample.DoctorId, Day).Returns([Entry(), Entry(OtherEntryId, Sample.OtherPatientId)]);
        await _service.CloseDayAsync(Sample.DoctorId, Day, "Removed.");
        await _waitlist.Received(2).TryEndAsync(Arg.Any<WaitlistEntry>(), WaitlistStatus.Closed, Sample.Now);
        await Told(Sample.PatientId, "Waitlist closed");
        await Told(Sample.OtherPatientId, "Waitlist closed");
    }

    [Fact]
    public async Task The_patient_sees_their_place_in_line()
    {
        InLine(Entry(OtherEntryId, Sample.OtherPatientId), Entry());
        _waitlist.GetForPatientAsync(Sample.PatientId, WaitlistService.HistoryLimit).Returns([Entry()]);
        var item = Assert.Single((await _service.GetMineAsync(Sample.Patient)).Value!);
        Assert.Equal(2, item.Position);
        Assert.False(item.CanAccept);
    }
}
