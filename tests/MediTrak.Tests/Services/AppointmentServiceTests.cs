using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MediTrack.Tests.Services;

/// <summary>F2 – the real AppointmentService with substitute repositories and a fixed clock (Sample.Now = 16:00 Dhaka).</summary>
public class AppointmentServiceTests
{
    private const string SlotId = "64b0000000000000000000c1";
    private const string HospitalId = "64b000000000000000000021";
    private const string ReceptionistId = "64b000000000000000000031";

    private static readonly RecordActor Receptionist = new(ReceptionistId, "Desk", Role.Receptionist);

    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IDoctorProfileRepository _doctors = Substitute.For<IDoctorProfileRepository>();
    private readonly IPatientProfileRepository _patients = Substitute.For<IPatientProfileRepository>();
    private readonly IHospitalRepository _hospitals = Substitute.For<IHospitalRepository>();
    private readonly ISlotRepository _slots = Substitute.For<ISlotRepository>();
    private readonly IAppointmentRepository _appointments = Substitute.For<IAppointmentRepository>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IWaitlistService _waitlist = Substitute.For<IWaitlistService>();
    private readonly FixedClock _clock = new(Sample.Now);
    private readonly AppointmentService _service;
    private Appointment? _saved;

    public AppointmentServiceTests()
    {
        _service = new AppointmentService(_users, _doctors, _patients, _hospitals, _slots, _appointments, _notifications,
            new BookingRules(_users, _doctors, _patients, _hospitals, _appointments, new ClinicTime("Asia/Dhaka")), _waitlist,
            new ClinicTime("Asia/Dhaka"), _clock, NullLogger<AppointmentService>.Instance);

        _users.GetByIdAsync(Sample.PatientId).Returns(Sample.PatientUser());
        _users.GetByIdAsync(Sample.OtherPatientId).Returns(Sample.PatientUser(Sample.OtherPatientId));
        _users.GetByIdAsync(Sample.DoctorId).Returns(DoctorUser(Sample.DoctorId, "Dr. One"));
        _doctors.GetByUserIdAsync(Sample.DoctorId).Returns(DoctorProfile(Sample.DoctorId));
        _patients.GetByUserIdAsync(Arg.Any<string>()).Returns(call => new PatientProfile { Id = call.Arg<string>() });
        _hospitals.GetByIdAsync(HospitalId).Returns(new Hospital { Id = HospitalId, Name = "Demo Hospital", IsActive = true });
        _hospitals.GetActiveAsync().Returns([new Hospital { Id = HospitalId, Name = "Demo Hospital", IsActive = true }]);
        StoreSlot(Sample.Now.AddHours(2));
        _appointments.GetForPatientAsync(default!).ReturnsForAnyArgs([]);
        _appointments.BookAsync(Arg.Any<Appointment>(), Arg.Any<DateTime>()).Returns(call =>
        {
            _saved = call.Arg<Appointment>();
            return BookingWriteResult.Booked;
        });
    }

    // ------------------------------------------------------------------ helpers

    private static User DoctorUser(string id, string name, bool active = true) =>
        new() { Id = id, Name = name, Email = $"{id}@test.local", Role = Role.Doctor, IsActive = active };

    private static DoctorProfile DoctorProfile(string id, DoctorVerificationStatus status = DoctorVerificationStatus.Approved) =>
        new() { Id = id, Specialty = "General Medicine", ConsultationFee = 1000m, LicenceNumber = "L-" + id, VerificationStatus = status };

    private Slot StoreSlot(DateTime startUtc, SlotStatus status = SlotStatus.Open)
    {
        var slot = new Slot
        {
            Id = SlotId, DoctorId = Sample.DoctorId, HospitalId = HospitalId, AvailabilityTemplateId = Sample.UnknownId,
            StartUtc = startUtc, EndUtc = startUtc.AddMinutes(30), Status = status
        };
        _slots.GetByIdAsync(SlotId).Returns(slot);
        return slot;
    }

    private Task<AppointmentResult<Appointment>> PatientBooks(string? patientId = null) =>
        _service.BookAsync(Sample.Patient, SlotId, patientId);

    private async Task AssertRefused(AppointmentOutcome expected, Task<AppointmentResult<Appointment>> booking)
    {
        var result = await booking;
        Assert.Equal(expected, result.Outcome);
        Assert.False(result.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
        await _appointments.DidNotReceive().BookAsync(Arg.Any<Appointment>(), Arg.Any<DateTime>());
    }

    // ------------------------------------------------------------------ booking: the normal case

    [Fact]
    public async Task Patient_books_an_open_future_slot()
    {
        var result = await PatientBooks();

        Assert.True(result.Succeeded, result.Message);
        Assert.Same(_saved, result.Value);
        Assert.True(ObjectIdIsValid(_saved!.Id));
        Assert.Equal(SlotId, _saved.SlotId);
        Assert.Equal(Sample.PatientId, _saved.PatientId);
        Assert.Equal("Pat One", _saved.PatientName);
        Assert.Equal(Sample.DoctorId, _saved.DoctorId);
        Assert.Equal("Dr. One", _saved.DoctorName);
        Assert.Equal(HospitalId, _saved.HospitalId);
        Assert.Equal("Demo Hospital", _saved.HospitalName);
        Assert.Equal(Sample.Now.AddHours(2), _saved.StartUtc);
        Assert.Equal(Sample.Now.AddHours(2).AddMinutes(30), _saved.EndUtc);
        Assert.Equal("2026-03-10", _saved.ClinicDate);
        Assert.Equal(AppointmentStatus.Confirmed, _saved.Status);   // F14: 2 hours ahead
        Assert.True(_saved.IsActive);
        Assert.Equal(Role.Patient, _saved.BookedByRole);
        Assert.Equal(Sample.PatientId, _saved.BookedByUserId);
        Assert.Equal(0, _saved.RescheduleCount);
        Assert.Equal(Sample.Now, _saved.CreatedAt);
        await _appointments.Received(1).BookAsync(_saved, Sample.Now);
    }

    [Fact]
    public async Task Booking_notifies_the_patient_and_the_doctor()
    {
        await PatientBooks();

        await _notifications.Received(1).SendAsync(Sample.PatientId, NotificationCategory.Appointment, "Appointment booked",
            Arg.Is<string>(m => m.Contains("Dr. One") && m.Contains("10 Mar 2026, 6:00 PM")), "/Appointment/Mine");
        await _notifications.Received(1).SendAsync(Sample.DoctorId, NotificationCategory.Appointment, "New appointment",
            Arg.Is<string>(m => m.Contains("Pat One")), "/Appointment/Schedule");
    }

    [Fact]
    public async Task A_failed_notification_does_not_undo_the_booking()
    {
        _notifications.SendAsync(default!, default, default!, default!, default).ThrowsAsyncForAnyArgs(new TimeoutException());
        Assert.True((await PatientBooks()).Succeeded);
    }

    // ------------------------------------------------------------------ rule 1: the slot

    [Theory]
    [InlineData(-60, AppointmentOutcome.SlotInPast)]
    [InlineData(0, AppointmentOutcome.SlotInPast)]   // starting exactly now is too late
    [InlineData(60, AppointmentOutcome.Success)]     // one minute ahead is allowed
    public async Task Slot_must_start_after_now(int secondsFromNow, AppointmentOutcome expected)
    {
        StoreSlot(Sample.Now.AddSeconds(secondsFromNow));
        Assert.Equal(expected, (await PatientBooks()).Outcome);
    }

    [Theory]
    [InlineData(SlotStatus.Held), InlineData(SlotStatus.Booked), InlineData(SlotStatus.Blocked)]
    public async Task Only_open_slots_can_be_booked(SlotStatus status)
    {
        StoreSlot(Sample.Now.AddHours(2), status);
        await AssertRefused(AppointmentOutcome.SlotUnavailable, PatientBooks());
    }

    [Theory]
    [InlineData(Sample.UnknownId), InlineData("not-an-id"), InlineData("")]
    public async Task Unknown_or_malformed_slot_is_unavailable(string slotId) =>
        await AssertRefused(AppointmentOutcome.SlotUnavailable, _service.BookAsync(Sample.Patient, slotId, null));

    // ------------------------------------------------------------------ rule 2: the doctor

    [Theory]
    [InlineData(DoctorVerificationStatus.Pending), InlineData(DoctorVerificationStatus.Rejected), InlineData(DoctorVerificationStatus.Suspended)]
    public async Task Doctor_must_be_approved(DoctorVerificationStatus status)
    {
        _doctors.GetByUserIdAsync(Sample.DoctorId).Returns(DoctorProfile(Sample.DoctorId, status));
        await AssertRefused(AppointmentOutcome.DoctorNotApproved, PatientBooks());
    }

    [Fact]
    public async Task Inactive_doctor_is_refused()
    {
        _users.GetByIdAsync(Sample.DoctorId).Returns(DoctorUser(Sample.DoctorId, "Dr. One", active: false));
        await AssertRefused(AppointmentOutcome.DoctorNotApproved, PatientBooks());
    }

    [Fact]
    public async Task Slot_whose_doctor_has_no_profile_is_not_found()
    {
        _doctors.GetByUserIdAsync(Sample.DoctorId).Returns((DoctorProfile?)null);
        await AssertRefused(AppointmentOutcome.NotFound, PatientBooks());
    }

    // ------------------------------------------------------------------ rule 3: the booking block

    [Theory]
    [InlineData(60, AppointmentOutcome.PatientBlocked)]  // still blocked for one minute
    [InlineData(0, AppointmentOutcome.Success)]          // the block ends exactly at BlockedUntil
    [InlineData(-3600, AppointmentOutcome.Success)]      // block already over
    public async Task Blocked_patient_cannot_book_until_the_block_ends(int blockedSecondsFromNow, AppointmentOutcome expected)
    {
        _patients.GetByUserIdAsync(Sample.PatientId)
            .Returns(new PatientProfile { Id = Sample.PatientId, BlockedUntil = Sample.Now.AddSeconds(blockedSecondsFromNow) });
        Assert.Equal(expected, (await PatientBooks()).Outcome);
    }

    [Fact]
    public async Task Patient_without_a_profile_is_not_blocked()
    {
        _patients.GetByUserIdAsync(Sample.PatientId).Returns((PatientProfile?)null);
        Assert.True((await PatientBooks()).Succeeded);
    }

    // ------------------------------------------------------------------ rules 4 and 5: one per doctor per day, no overlaps

    [Fact]
    public async Task Second_booking_with_the_same_doctor_on_the_same_day_is_refused()
    {
        _appointments.HasActiveOnDayAsync(Sample.PatientId, Sample.DoctorId, "2026-03-10").Returns(true);
        await AssertRefused(AppointmentOutcome.AlreadyBookedThatDay, PatientBooks());
    }

    [Theory]
    [InlineData(17, 30, "2026-03-10")]   // 23:30 Dhaka on the 10th
    [InlineData(18, 30, "2026-03-11")]   // 00:30 Dhaka on the 11th, although still the 10th in UTC
    public async Task The_day_is_the_Dhaka_calendar_day(int utcHour, int utcMinute, string expectedDay)
    {
        _appointments.HasActiveOnDayAsync(Sample.PatientId, Sample.DoctorId, "2026-03-10").Returns(true);
        StoreSlot(new DateTime(2026, 3, 10, utcHour, utcMinute, 0, DateTimeKind.Utc));

        var result = await PatientBooks();

        if (expectedDay == "2026-03-10")
            Assert.Equal(AppointmentOutcome.AlreadyBookedThatDay, result.Outcome);
        else
            Assert.Equal(expectedDay, result.Value!.ClinicDate);
    }

    [Fact]
    public async Task Same_doctor_on_another_day_and_another_doctor_on_the_same_day_are_allowed()
    {
        _appointments.HasActiveOnDayAsync(Sample.PatientId, Sample.OtherDoctorId, "2026-03-10").Returns(true);
        _appointments.HasActiveOnDayAsync(Sample.PatientId, Sample.DoctorId, "2026-03-11").Returns(true);
        Assert.True((await PatientBooks()).Succeeded);
    }

    [Fact]
    public async Task Overlapping_booking_with_any_doctor_is_refused()
    {
        _appointments.HasActiveOverlapAsync(Sample.PatientId, Sample.Now.AddHours(2), Sample.Now.AddHours(2).AddMinutes(30)).Returns(true);
        await AssertRefused(AppointmentOutcome.OverlappingBooking, PatientBooks());
    }

    // ------------------------------------------------------------------ rule 6: what the transaction reports

    [Theory]
    [InlineData(BookingWriteResult.SlotTaken, AppointmentOutcome.SlotUnavailable)]
    [InlineData(BookingWriteResult.DuplicateDay, AppointmentOutcome.AlreadyBookedThatDay)]
    [InlineData(BookingWriteResult.TransactionsUnsupported, AppointmentOutcome.DatabaseUnavailable)]
    public async Task Transaction_failures_become_friendly_outcomes(BookingWriteResult written, AppointmentOutcome expected)
    {
        _appointments.BookAsync(Arg.Any<Appointment>(), Arg.Any<DateTime>()).Returns(written);

        var result = await PatientBooks();

        Assert.Equal(expected, result.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
        await _notifications.DidNotReceiveWithAnyArgs().SendAsync(default!, default, default!, default!, default);
    }

    // ------------------------------------------------------------------ rule 7: who books for whom

    [Fact]
    public async Task Receptionist_books_for_the_chosen_patient()
    {
        var result = await _service.BookAsync(Receptionist, SlotId, Sample.PatientId);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(Sample.PatientId, _saved!.PatientId);
        Assert.Equal(Role.Receptionist, _saved.BookedByRole);
        Assert.Equal(ReceptionistId, _saved.BookedByUserId);
    }

    [Theory]
    [InlineData(null), InlineData(""), InlineData("  ")]
    public async Task Receptionist_must_choose_a_patient(string? patientId) =>
        await AssertRefused(AppointmentOutcome.Invalid, _service.BookAsync(Receptionist, SlotId, patientId));

    [Theory]
    [InlineData(Sample.DoctorId), InlineData(Sample.UnknownId), InlineData("not-an-id")]
    public async Task Receptionist_cannot_book_for_a_non_patient_or_unknown_id(string patientId) =>
        await AssertRefused(AppointmentOutcome.NotFound, _service.BookAsync(Receptionist, SlotId, patientId));

    [Fact]
    public async Task Inactive_patient_cannot_be_booked()
    {
        var user = Sample.PatientUser();
        user.IsActive = false;
        _users.GetByIdAsync(Sample.PatientId).Returns(user);
        await AssertRefused(AppointmentOutcome.Invalid, PatientBooks());
    }

    [Fact]
    public async Task Patient_cannot_book_for_another_patient() =>
        await AssertRefused(AppointmentOutcome.AccessDenied, PatientBooks(Sample.OtherPatientId));

    [Fact]
    public async Task Patient_passing_their_own_id_is_fine() => Assert.True((await PatientBooks(Sample.PatientId)).Succeeded);

    [Theory]
    [InlineData(Role.Doctor), InlineData(Role.Pharmacist), InlineData(Role.Admin)]
    public async Task Other_roles_cannot_book(Role role) =>
        await AssertRefused(AppointmentOutcome.AccessDenied, _service.BookAsync(Sample.ActorWith(role), SlotId, Sample.PatientId));

    // ------------------------------------------------------------------ choosing a patient, a doctor and a slot

    [Fact]
    public async Task Receptionist_searches_active_patients()
    {
        _users.SearchByRoleAsync(Role.Patient, "pat", AppointmentService.PatientSearchLimit).Returns([Sample.PatientUser()]);
        var result = await _service.SearchPatientsAsync(Receptionist, "pat");
        Assert.Equal(Sample.PatientId, Assert.Single(result.Value!).Id);
    }

    [Theory]
    [InlineData(Role.Patient), InlineData(Role.Doctor), InlineData(Role.Admin)]
    public async Task Only_receptionists_search_patients(Role role) =>
        Assert.Equal(AppointmentOutcome.AccessDenied, (await _service.SearchPatientsAsync(Sample.ActorWith(role), null)).Outcome);

    [Fact]
    public async Task Bookable_doctors_are_approved_active_doctors_sorted_by_name()
    {
        const string zed = "64b000000000000000000013", inactive = "64b000000000000000000014", notADoctor = "64b000000000000000000015";
        _doctors.GetByVerificationStatusAsync(DoctorVerificationStatus.Approved).Returns(
            [DoctorProfile(zed), DoctorProfile(Sample.DoctorId), DoctorProfile(inactive), DoctorProfile(notADoctor)]);
        _users.GetByIdsAsync(Arg.Any<IEnumerable<string>>()).Returns(
        [
            DoctorUser(zed, "Dr. Zed"), DoctorUser(Sample.DoctorId, "Dr. One"), DoctorUser(inactive, "Dr. Gone", active: false),
            Sample.PatientUser(notADoctor)
        ]);

        var result = await _service.GetBookableDoctorsAsync(Sample.Patient);

        Assert.Equal(["Dr. One", "Dr. Zed"], result.Value!.Select(d => d.Name));
        Assert.Equal(1000m, result.Value![0].ConsultationFee);
    }

    [Theory]
    [InlineData(Role.Doctor), InlineData(Role.Pharmacist), InlineData(Role.Admin)]
    public async Task Other_roles_cannot_list_doctors_or_slots(Role role)
    {
        Assert.Equal(AppointmentOutcome.AccessDenied, (await _service.GetBookableDoctorsAsync(Sample.ActorWith(role))).Outcome);
        Assert.Equal(AppointmentOutcome.AccessDenied, (await _service.GetSlotsAsync(Sample.ActorWith(role), Sample.DoctorId, null)).Outcome);
    }

    private Slot ListedSlot(string id, int hoursAhead, SlotStatus status) => new()
    {
        Id = id, DoctorId = Sample.DoctorId, HospitalId = HospitalId, Status = status,
        StartUtc = Sample.Now.AddHours(hoursAhead), EndUtc = Sample.Now.AddHours(hoursAhead).AddMinutes(30)
    };

    [Fact]
    public async Task Slots_cover_now_to_the_end_of_the_booking_window()
    {
        var slot = ListedSlot(SlotId, 3, SlotStatus.Open);
        _slots.GetVisibleForDoctorAsync(Sample.DoctorId, Sample.Now, Sample.Now.AddDays(AppointmentService.BookingWindowDays)).Returns([slot]);

        var result = await _service.GetSlotsAsync(Sample.Patient, Sample.DoctorId, null);

        Assert.Equal("Dr. One", result.Value!.Doctor.Name);
        Assert.Equal(new SlotOption(SlotId, "Demo Hospital", slot.StartUtc, slot.EndUtc, SlotAvailability.Available), Assert.Single(result.Value.Slots));
    }

    [Fact]
    public async Task Slots_booked_by_others_are_listed_as_booked_and_the_patients_own_as_theirs()
    {
        const string othersSlot = "64b0000000000000000000c2", heldSlot = "64b0000000000000000000c3", mySlot = "64b0000000000000000000c4";
        _slots.GetVisibleForDoctorAsync(default!, default, default).ReturnsForAnyArgs(
        [
            ListedSlot(SlotId, 1, SlotStatus.Open), ListedSlot(othersSlot, 2, SlotStatus.Booked),
            ListedSlot(heldSlot, 3, SlotStatus.Held), ListedSlot(mySlot, 4, SlotStatus.Booked)
        ]);
        _appointments.GetForPatientAsync(Sample.PatientId).Returns(
        [
            new Appointment { SlotId = mySlot, IsActive = true },
            new Appointment { SlotId = othersSlot, IsActive = false }   // the patient's old cancelled booking of that slot
        ]);

        var result = await _service.GetSlotsAsync(Sample.Patient, Sample.DoctorId, null);

        Assert.Equal(
            [SlotAvailability.Available, SlotAvailability.Booked, SlotAvailability.OnHold, SlotAvailability.YourBooking],
            result.Value!.Slots.Select(s => s.Availability));
    }

    [Fact]
    public async Task Receptionist_sees_the_chosen_patients_booking_as_theirs()
    {
        _slots.GetVisibleForDoctorAsync(default!, default, default).ReturnsForAnyArgs([ListedSlot(SlotId, 2, SlotStatus.Booked)]);
        _appointments.GetForPatientAsync(Sample.OtherPatientId).Returns([new Appointment { SlotId = SlotId, IsActive = true }]);

        var forOther = await _service.GetSlotsAsync(Receptionist, Sample.DoctorId, Sample.OtherPatientId);
        var forPatient = await _service.GetSlotsAsync(Receptionist, Sample.DoctorId, Sample.PatientId);

        Assert.Equal(SlotAvailability.YourBooking, Assert.Single(forOther.Value!.Slots).Availability);
        Assert.Equal(SlotAvailability.Booked, Assert.Single(forPatient.Value!.Slots).Availability);
    }

    [Fact]
    public async Task Patient_cannot_list_slots_as_another_patient() =>
        Assert.Equal(AppointmentOutcome.AccessDenied, (await _service.GetSlotsAsync(Sample.Patient, Sample.DoctorId, Sample.OtherPatientId)).Outcome);

    [Fact]
    public async Task Slots_of_an_unapproved_doctor_are_not_shown()
    {
        _doctors.GetByUserIdAsync(Sample.DoctorId).Returns(DoctorProfile(Sample.DoctorId, DoctorVerificationStatus.Suspended));
        Assert.Equal(AppointmentOutcome.DoctorNotApproved, (await _service.GetSlotsAsync(Sample.Patient, Sample.DoctorId, null)).Outcome);
        await _slots.DidNotReceiveWithAnyArgs().GetVisibleForDoctorAsync(default!, default, default);
    }

    [Theory]
    [InlineData("not-an-id"), InlineData(Sample.UnknownId), InlineData(Sample.PatientId)]
    public async Task Slots_of_an_unknown_doctor_are_not_found(string doctorId) =>
        Assert.Equal(AppointmentOutcome.NotFound, (await _service.GetSlotsAsync(Sample.Patient, doctorId, null)).Outcome);

    // ------------------------------------------------------------------ lists

    [Fact]
    public async Task Patient_sees_only_their_own_appointments()
    {
        _appointments.GetForPatientAsync(Sample.PatientId).Returns([new Appointment { PatientId = Sample.PatientId }]);

        Assert.Single((await _service.GetPatientAppointmentsAsync(Sample.Patient, null)).Value!);
        Assert.Equal(AppointmentOutcome.AccessDenied,
            (await _service.GetPatientAppointmentsAsync(Sample.Patient, Sample.OtherPatientId)).Outcome);
        await _appointments.DidNotReceive().GetForPatientAsync(Sample.OtherPatientId);
    }

    [Fact]
    public async Task Receptionist_sees_the_chosen_patients_appointments()
    {
        _appointments.GetForPatientAsync(Sample.OtherPatientId).Returns([new Appointment(), new Appointment()]);
        Assert.Equal(2, (await _service.GetPatientAppointmentsAsync(Receptionist, Sample.OtherPatientId)).Value!.Count);
    }

    [Fact]
    public async Task Doctor_schedule_starts_at_midnight_Dhaka_today()
    {
        var midnightDhakaUtc = new DateTime(2026, 3, 9, 18, 0, 0, DateTimeKind.Utc); // 00:00 on 10 March in Dhaka
        _appointments.GetForDoctorAsync(Sample.DoctorId, midnightDhakaUtc, midnightDhakaUtc.AddDays(AppointmentService.BookingWindowDays + 1))
            .Returns([new Appointment()]);

        Assert.Single((await _service.GetDoctorScheduleAsync(Sample.Doctor)).Value!);
    }

    [Theory]
    [InlineData(Role.Patient), InlineData(Role.Receptionist), InlineData(Role.Admin)]
    public async Task Only_doctors_have_a_schedule(Role role) =>
        Assert.Equal(AppointmentOutcome.AccessDenied, (await _service.GetDoctorScheduleAsync(Sample.ActorWith(role))).Outcome);

    // ------------------------------------------------------------------ F3 – cancellation and rescheduling policy

    private static Appointment ChangeableAppointment(DateTime? start = null) => new()
    {
        Id = "64b0000000000000000000d1", SlotId = SlotId, PatientId = Sample.PatientId, PatientName = "Pat One",
        DoctorId = Sample.DoctorId, DoctorName = "Dr. One", HospitalId = HospitalId, HospitalName = "Demo Hospital",
        StartUtc = start ?? Sample.Now.AddHours(4), EndUtc = (start ?? Sample.Now.AddHours(4)).AddMinutes(30),
        ClinicDate = "2026-03-10", Status = AppointmentStatus.Booked, IsActive = true
    };

    [Fact]
    public async Task Patient_can_cancel_more_than_two_hours_before_start_and_slot_is_released()
    {
        var appointment = ChangeableAppointment(Sample.Now.AddHours(30));
        _appointments.GetByIdAsync(appointment.Id!).Returns(appointment);

        var result = await _service.CancelAsync(Sample.Patient, appointment.Id!);

        Assert.True(result.Succeeded, result.Message);
        await _appointments.Received(1).CancelAndReleaseSlotAsync(appointment,
            "Cancelled by the patient.", SlotRelease.Open, Sample.Now, true, false);
        await _patients.DidNotReceive().RegisterBookingStrikeAsync(Arg.Any<string>(), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task Cancellation_at_exactly_two_hours_is_refused()
    {
        var appointment = ChangeableAppointment(Sample.Now.AddHours(2));
        _appointments.GetByIdAsync(appointment.Id!).Returns(appointment);

        var result = await _service.CancelAsync(Sample.Patient, appointment.Id!);

        Assert.Equal(AppointmentOutcome.TooLateToChange, result.Outcome);
        await _appointments.DidNotReceiveWithAnyArgs().CancelAndReleaseSlotAsync(default!, default!, default, default);
    }

    [Fact]
    public async Task Cancellation_inside_24_hours_but_outside_two_hours_records_a_strike()
    {
        var appointment = ChangeableAppointment(Sample.Now.AddHours(12));
        _appointments.GetByIdAsync(appointment.Id!).Returns(appointment);
        _appointments.CancelAndReleaseSlotAsync(Arg.Any<Appointment>(), Arg.Any<string>(), SlotRelease.Open, Sample.Now, true, true)
            .Returns(CancelWriteResult.Cancelled);

        var result = await _service.CancelAsync(Sample.Patient, appointment.Id!);

        Assert.True(result.Succeeded);
        await _appointments.Received(1).CancelAndReleaseSlotAsync(appointment,
            "Cancelled by the patient.", SlotRelease.Open, Sample.Now, true, true);
        await _patients.DidNotReceive().RegisterBookingStrikeAsync(Arg.Any<string>(), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task Cancellation_at_exactly_24_hours_is_not_late()
    {
        var appointment = ChangeableAppointment(Sample.Now.AddHours(24));
        _appointments.GetByIdAsync(appointment.Id!).Returns(appointment);
        _appointments.CancelAndReleaseSlotAsync(Arg.Any<Appointment>(), Arg.Any<string>(), SlotRelease.Open, Sample.Now, true, false)
            .Returns(CancelWriteResult.Cancelled);

        Assert.True((await _service.CancelAsync(Sample.Patient, appointment.Id!)).Succeeded);
        await _patients.DidNotReceive().RegisterBookingStrikeAsync(Arg.Any<string>(), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task Rescheduling_updates_the_existing_appointment_and_increments_count()
    {
        const string replacementId = "64b0000000000000000000c9";
        var appointment = ChangeableAppointment();
        var replacement = new Slot { Id = replacementId, DoctorId = Sample.DoctorId, HospitalId = HospitalId,
            StartUtc = Sample.Now.AddHours(6), EndUtc = Sample.Now.AddHours(6).AddMinutes(30), Status = SlotStatus.Open };
        _appointments.GetByIdAsync(appointment.Id!).Returns(appointment);
        _slots.GetByIdAsync(replacementId).Returns(replacement);
        _appointments.RescheduleAsync(Arg.Any<Appointment>(), replacement, Sample.Now).Returns(RescheduleWriteResult.Rescheduled);
        var oldSlotId = appointment.SlotId;

        var result = await _service.RescheduleAsync(Sample.Patient, appointment.Id!, replacementId);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(replacementId, appointment.SlotId);
        Assert.Equal(replacement.StartUtc, appointment.StartUtc);
        Assert.Equal(1, appointment.RescheduleCount);
        await _waitlist.Received(1).AllocateFreedSlotAsync(oldSlotId);   // F5
        await _appointments.Received(1).RescheduleAsync(Arg.Is<Appointment>(a => a.Id == appointment.Id && a.ClinicDate == "2026-03-10"), replacement, Sample.Now);
        await _notifications.Received(1).SendAsync(Sample.PatientId, NotificationCategory.Appointment,
            "Appointment rescheduled", Arg.Any<string>(), "/Appointment/Mine");
        await _notifications.Received(1).SendAsync(Sample.DoctorId, NotificationCategory.Appointment,
            "Appointment rescheduled", Arg.Any<string>(), "/Appointment/Schedule");
    }

    [Theory]   // F14
    [InlineData(180, AppointmentStatus.Booked, "Please confirm it by 10 Mar 2026, 5:00 PM")]
    [InlineData(179, AppointmentStatus.Confirmed, "already confirmed")]
    public async Task Booking_three_hours_ahead_or_more_must_be_confirmed(int minutesAhead, AppointmentStatus expected, string note)
    {
        StoreSlot(Sample.Now.AddMinutes(minutesAhead));
        Assert.True((await PatientBooks()).Succeeded);
        Assert.Equal(expected, _saved!.Status);
        await _notifications.Received(1).SendAsync(Sample.PatientId, NotificationCategory.Appointment, "Appointment booked",
            Arg.Is<string>(m => m.Contains(note)), "/Appointment/Mine");
    }

    [Theory]   // F14
    [InlineData(180, true, AppointmentStatus.Booked)]
    [InlineData(179, true, AppointmentStatus.Confirmed)]
    [InlineData(180, false, AppointmentStatus.Confirmed)]   // not saved: the appointment keeps its own status
    public async Task A_new_time_needs_a_new_confirmation(int minutesAhead, bool saved, AppointmentStatus expected)
    {
        const string replacementId = "64b0000000000000000000c9";
        var appointment = ChangeableAppointment();
        appointment.Status = AppointmentStatus.Confirmed;
        var start = Sample.Now.AddMinutes(minutesAhead);
        var replacement = new Slot { Id = replacementId, DoctorId = Sample.DoctorId, HospitalId = HospitalId,
            StartUtc = start, EndUtc = start.AddMinutes(30), Status = SlotStatus.Open };
        _appointments.GetByIdAsync(appointment.Id!).Returns(appointment);
        _slots.GetByIdAsync(replacementId).Returns(replacement);
        AppointmentStatus? written = null;
        _appointments.RescheduleAsync(Arg.Do<Appointment>(a => written = a.Status), replacement, Sample.Now)
            .Returns(saved ? RescheduleWriteResult.Rescheduled : RescheduleWriteResult.SlotTaken);

        Assert.Equal(saved, (await _service.RescheduleAsync(Sample.Patient, appointment.Id!, replacementId)).Succeeded);
        Assert.Equal(minutesAhead >= 180 ? AppointmentStatus.Booked : AppointmentStatus.Confirmed, written);
        Assert.Equal(expected, appointment.Status);
    }

    [Fact]
    public async Task Rescheduling_at_exactly_two_hours_is_refused()
    {
        var appointment = ChangeableAppointment(Sample.Now.AddHours(2));
        _appointments.GetByIdAsync(appointment.Id!).Returns(appointment);

        var result = await _service.RescheduleAsync(Sample.Patient, appointment.Id!, "64b0000000000000000000c9");

        Assert.Equal(AppointmentOutcome.TooLateToChange, result.Outcome);
        await _appointments.DidNotReceiveWithAnyArgs().RescheduleAsync(default!, default!, default);
    }

    [Fact]
    public async Task Doctor_leave_rescheduling_can_override_the_two_hour_cutoff()
    {
        const string replacementId = "64b0000000000000000000ca";
        var appointment = ChangeableAppointment(Sample.Now.AddHours(1));
        var replacement = new Slot { Id = replacementId, DoctorId = Sample.DoctorId, HospitalId = HospitalId,
            StartUtc = Sample.Now.AddHours(5), EndUtc = Sample.Now.AddHours(5).AddMinutes(30), Status = SlotStatus.Open };
        _appointments.GetByIdAsync(appointment.Id!).Returns(appointment);
        _slots.GetByIdAsync(replacementId).Returns(replacement);
        _appointments.RescheduleAsync(Arg.Any<Appointment>(), replacement, Sample.Now, true).Returns(RescheduleWriteResult.Rescheduled);

        var result = await _service.RescheduleForDoctorLeaveAsync(Sample.Patient, appointment.Id!, replacementId);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(replacementId, result.Value!.SlotId);
        await _appointments.Received(1).RescheduleAsync(Arg.Any<Appointment>(), replacement, Sample.Now, true);
        await _waitlist.DidNotReceive().AllocateFreedSlotAsync(SlotId);
    }

    [Fact]
    public async Task Cancellation_notifies_patient_and_doctor_independently()
    {
        var appointment = ChangeableAppointment();
        _appointments.GetByIdAsync(appointment.Id!).Returns(appointment);
        _notifications.SendAsync(Arg.Any<string>(), Arg.Any<NotificationCategory>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>())
            .Returns(Task.FromResult<Notification?>(null));

        Assert.True((await _service.CancelAsync(Sample.Patient, appointment.Id!)).Succeeded);
        await _notifications.Received(1).SendAsync(Sample.PatientId, NotificationCategory.Appointment,
            AppointmentNotices.CancelledTitle, Arg.Any<string>(), "/Appointment/Book");
        await _notifications.Received(1).SendAsync(Sample.DoctorId, NotificationCategory.Appointment,
            "Appointment cancelled", Arg.Any<string>(), "/Appointment/Schedule");
    }

    [Fact]
    public async Task Third_reschedule_is_refused_without_repository_write()
    {
        var appointment = ChangeableAppointment();
        appointment.RescheduleCount = 2;
        _appointments.GetByIdAsync(appointment.Id!).Returns(appointment);

        var result = await _service.RescheduleAsync(Sample.Patient, appointment.Id!, SlotId);

        Assert.Equal(AppointmentOutcome.RescheduleLimitReached, result.Outcome);
        await _appointments.DidNotReceiveWithAnyArgs().RescheduleAsync(default!, default!, default);
    }

    [Fact]
    public async Task Another_patient_cannot_cancel_an_appointment()
    {
        var appointment = ChangeableAppointment();
        _appointments.GetByIdAsync(appointment.Id!).Returns(appointment);
        var other = new RecordActor(Sample.OtherPatientId, "Other", Role.Patient);

        Assert.Equal(AppointmentOutcome.AccessDenied, (await _service.CancelAsync(other, appointment.Id!)).Outcome);
        await _appointments.DidNotReceiveWithAnyArgs().CancelAndReleaseSlotAsync(default!, default!, default, default);
    }

    [Theory]
    [InlineData(AppointmentStatus.CheckedIn)]
    [InlineData(AppointmentStatus.InConsultation)]
    [InlineData(AppointmentStatus.Completed)]
    [InlineData(AppointmentStatus.NoShow)]
    [InlineData(AppointmentStatus.Cancelled)]
    public async Task Only_booked_or_confirmed_appointments_can_be_cancelled(AppointmentStatus status)
    {
        var appointment = ChangeableAppointment();
        appointment.Status = status;
        appointment.IsActive = Appointment.IsActiveStatus(status);
        _appointments.GetByIdAsync(appointment.Id!).Returns(appointment);

        Assert.Equal(AppointmentOutcome.Invalid, (await _service.CancelAsync(Sample.Patient, appointment.Id!)).Outcome);
        await _appointments.DidNotReceiveWithAnyArgs().CancelAndReleaseSlotAsync(default!, default!, default, default);
    }

    [Fact]
    public async Task Receptionist_can_cancel_for_the_selected_patient()
    {
        var appointment = ChangeableAppointment(Sample.Now.AddHours(30));
        _appointments.GetByIdAsync(appointment.Id!).Returns(appointment);

        var result = await _service.CancelAsync(Receptionist, appointment.Id!);

        Assert.True(result.Succeeded, result.Message);
        await _appointments.Received(1).CancelAndReleaseSlotAsync(appointment,
            $"Cancelled by receptionist {Receptionist.Name}.", SlotRelease.Open, Sample.Now, true, false);
        await _waitlist.Received(1).AllocateFreedSlotAsync(appointment.SlotId);   // F5
    }

    [Fact]
    public async Task A_booking_block_prevents_rescheduling()
    {
        const string replacementId = "64b0000000000000000000ca";
        var appointment = ChangeableAppointment();
        var replacement = new Slot { Id = replacementId, DoctorId = Sample.DoctorId, HospitalId = HospitalId,
            StartUtc = Sample.Now.AddHours(6), EndUtc = Sample.Now.AddHours(6).AddMinutes(30), Status = SlotStatus.Open };
        _appointments.GetByIdAsync(appointment.Id!).Returns(appointment);
        _slots.GetByIdAsync(replacementId).Returns(replacement);
        _patients.GetByUserIdAsync(Sample.PatientId).Returns(new PatientProfile { Id = Sample.PatientId, BlockedUntil = Sample.Now.AddDays(1) });

        var result = await _service.RescheduleAsync(Sample.Patient, appointment.Id!, replacementId);

        Assert.Equal(AppointmentOutcome.PatientBlocked, result.Outcome);
        await _appointments.DidNotReceiveWithAnyArgs().RescheduleAsync(default!, default!, default);
    }

    private static bool ObjectIdIsValid(string? id) => MongoDB.Bson.ObjectId.TryParse(id, out _);
}
