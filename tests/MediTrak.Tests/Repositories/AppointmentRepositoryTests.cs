using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace MediTrack.Tests.Repositories;

// F2 – real MongoDB. Every test uses new doctor and patient ids, so tests cannot see each other's documents.
// Booking tests need a replica set (RequireTransactions): they are skipped on a standalone server.

[Collection("mongo")]
public class AppointmentRepositoryTests(MongoFixture mongo)
{
    private static string NewId() => ObjectId.GenerateNewId().ToString();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTime Now = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddHours(4), DateTimeKind.Utc); // 10:00 Dhaka

    private async Task<Slot> StoredSlot(string doctorId, DateTime startUtc, SlotStatus status = SlotStatus.Open)
    {
        var slot = new Slot
        {
            Id = NewId(), DoctorId = doctorId, HospitalId = NewId(), AvailabilityTemplateId = NewId(),
            StartUtc = startUtc, EndUtc = startUtc.AddMinutes(30), Status = status, CreatedAt = Now
        };
        await mongo.Context.Slots.InsertOneAsync(slot, cancellationToken: Ct);
        return slot;
    }

    private static Appointment For(Slot slot, string patientId, string? clinicDate = null) => new()
    {
        Id = NewId(), SlotId = slot.Id!, PatientId = patientId, PatientName = "Pat", DoctorId = slot.DoctorId,
        DoctorName = "Dr", HospitalId = slot.HospitalId, HospitalName = "Hospital", StartUtc = slot.StartUtc, EndUtc = slot.EndUtc,
        ClinicDate = clinicDate ?? slot.StartUtc.AddHours(6).ToString("yyyy-MM-dd"), Status = AppointmentStatus.Booked, IsActive = true,
        BookedByUserId = patientId, BookedByRole = Role.Patient, CreatedAt = Now
    };

    private async Task<Slot> SlotAfterwards(Slot slot) =>
        await mongo.Context.Slots.Find(s => s.Id == slot.Id).FirstAsync(Ct);

    // ------------------------------------------------------------------ the booking transaction

    [Fact]
    public async Task BookAsync_marks_the_slot_booked_and_saves_the_appointment()
    {
        var repo = new AppointmentRepository(mongo.RequireTransactions());
        var slot = await StoredSlot(NewId(), Now.AddHours(2));
        var appointment = For(slot, NewId());

        Assert.Equal(BookingWriteResult.Booked, await repo.BookAsync(appointment, Now));

        var savedSlot = await SlotAfterwards(slot);
        Assert.Equal(SlotStatus.Booked, savedSlot.Status);
        Assert.Equal(appointment.Id, savedSlot.AppointmentId);
        var saved = await repo.GetByIdAsync(appointment.Id!);
        Assert.Equivalent(appointment, saved);
        Assert.Equal(DateTimeKind.Utc, saved!.StartUtc.Kind);
    }

    [Fact]
    public async Task Two_simultaneous_bookings_of_one_slot_exactly_one_wins()
    {
        var repo = new AppointmentRepository(mongo.RequireTransactions());
        var other = new AppointmentRepository(mongo.Context);
        var slot = await StoredSlot(NewId(), Now.AddHours(2));
        var first = For(slot, NewId());
        var second = For(slot, NewId());

        var results = await Task.WhenAll(repo.BookAsync(first, Now), other.BookAsync(second, Now));

        Assert.Single(results, r => r == BookingWriteResult.Booked);
        Assert.Single(results, r => r == BookingWriteResult.SlotTaken);
        Assert.Equal(1, await mongo.Context.Appointments.CountDocumentsAsync(a => a.SlotId == slot.Id, cancellationToken: Ct));
        var winner = results[0] == BookingWriteResult.Booked ? first : second;
        Assert.Equal(winner.Id, (await SlotAfterwards(slot)).AppointmentId);
    }

    [Fact]
    public async Task Many_simultaneous_bookings_of_one_slot_still_only_one_wins()
    {
        mongo.RequireTransactions();
        var slot = await StoredSlot(NewId(), Now.AddHours(2));
        var attempts = Enumerable.Range(0, 8)
            .Select(_ => new AppointmentRepository(mongo.Context).BookAsync(For(slot, NewId()), Now));

        var results = await Task.WhenAll(attempts);

        Assert.Single(results, r => r == BookingWriteResult.Booked);
        Assert.Equal(1, await mongo.Context.Appointments.CountDocumentsAsync(a => a.SlotId == slot.Id, cancellationToken: Ct));
    }

    [Theory]
    [InlineData(SlotStatus.Held), InlineData(SlotStatus.Booked), InlineData(SlotStatus.Blocked)]
    public async Task BookAsync_refuses_a_slot_that_is_not_open(SlotStatus status)
    {
        var repo = new AppointmentRepository(mongo.RequireTransactions());
        var slot = await StoredSlot(NewId(), Now.AddHours(2), status);

        Assert.Equal(BookingWriteResult.SlotTaken, await repo.BookAsync(For(slot, NewId()), Now));
        Assert.Equal(0, await mongo.Context.Appointments.CountDocumentsAsync(a => a.SlotId == slot.Id, cancellationToken: Ct));
    }

    [Theory]
    [InlineData(0), InlineData(-30)]
    public async Task BookAsync_refuses_a_slot_that_has_started(int minutesFromNow)
    {
        var repo = new AppointmentRepository(mongo.RequireTransactions());
        var slot = await StoredSlot(NewId(), Now.AddMinutes(minutesFromNow));

        Assert.Equal(BookingWriteResult.SlotTaken, await repo.BookAsync(For(slot, NewId()), Now));
        Assert.Equal(SlotStatus.Open, (await SlotAfterwards(slot)).Status);
    }

    [Fact]
    public async Task Second_booking_same_patient_doctor_and_day_is_refused_and_rolled_back()
    {
        var repo = new AppointmentRepository(mongo.RequireTransactions());
        var doctorId = NewId();
        var patientId = NewId();
        var morning = await StoredSlot(doctorId, Now.AddHours(1));
        var afternoon = await StoredSlot(doctorId, Now.AddHours(4));
        Assert.Equal(BookingWriteResult.Booked, await repo.BookAsync(For(morning, patientId, "2030-01-01"), Now));

        var second = await repo.BookAsync(For(afternoon, patientId, "2030-01-01"), Now);

        Assert.Equal(BookingWriteResult.DuplicateDay, second);
        // Rollback: the slot update made inside the failed transaction is undone.
        var after = await SlotAfterwards(afternoon);
        Assert.Equal(SlotStatus.Open, after.Status);
        Assert.Null(after.AppointmentId);
    }

    [Fact]
    public async Task Same_day_booking_is_allowed_again_once_the_first_is_inactive()
    {
        var repo = new AppointmentRepository(mongo.RequireTransactions());
        var doctorId = NewId();
        var patientId = NewId();
        var first = For(await StoredSlot(doctorId, Now.AddHours(1)), patientId, "2030-01-02");
        Assert.Equal(BookingWriteResult.Booked, await repo.BookAsync(first, Now));
        await mongo.Context.Appointments.UpdateOneAsync(a => a.Id == first.Id,
            Builders<Appointment>.Update.Set(a => a.Status, AppointmentStatus.Cancelled).Set(a => a.IsActive, false), cancellationToken: Ct);

        var again = For(await StoredSlot(doctorId, Now.AddHours(4)), patientId, "2030-01-02");

        Assert.Equal(BookingWriteResult.Booked, await repo.BookAsync(again, Now));
    }

    [Fact]
    public async Task Same_patient_can_book_another_doctor_the_same_day()
    {
        var repo = new AppointmentRepository(mongo.RequireTransactions());
        var patientId = NewId();
        Assert.Equal(BookingWriteResult.Booked, await repo.BookAsync(For(await StoredSlot(NewId(), Now.AddHours(1)), patientId, "2030-01-03"), Now));
        Assert.Equal(BookingWriteResult.Booked, await repo.BookAsync(For(await StoredSlot(NewId(), Now.AddHours(3)), patientId, "2030-01-03"), Now));
    }

    [Fact]
    public async Task BookAsync_needs_the_appointment_id_in_advance()
    {
        var repo = new AppointmentRepository(mongo.Context);
        var appointment = For(await StoredSlot(NewId(), Now.AddHours(1)), NewId());
        appointment.Id = null;
        await Assert.ThrowsAsync<ArgumentException>(() => repo.BookAsync(appointment, Now));
    }

    [Fact]
    public async Task On_a_standalone_server_BookAsync_reports_that_transactions_are_unsupported()
    {
        var context = mongo.Context;
        Assert.SkipWhen(mongo.SupportsTransactions, "The test server is a replica set, so transactions are supported.");
        var slot = await StoredSlot(NewId(), Now.AddHours(1));

        Assert.Equal(BookingWriteResult.TransactionsUnsupported, await new AppointmentRepository(context).BookAsync(For(slot, NewId()), Now));
        Assert.Equal(SlotStatus.Open, (await SlotAfterwards(slot)).Status);
    }

    // ------------------------------------------------------------------ the unique partial indexes (no transaction needed)

    [Fact]
    public async Task Index_refuses_a_second_active_booking_for_the_same_patient_doctor_and_day()
    {
        var doctorId = NewId();
        var patientId = NewId();
        await mongo.Context.Appointments.InsertOneAsync(For(await StoredSlot(doctorId, Now.AddHours(1)), patientId, "2030-02-01"), cancellationToken: Ct);

        var duplicate = For(await StoredSlot(doctorId, Now.AddHours(3)), patientId, "2030-02-01");
        var ex = await Assert.ThrowsAsync<MongoWriteException>(() => mongo.Context.Appointments.InsertOneAsync(duplicate, cancellationToken: Ct));
        Assert.Equal(ServerErrorCategory.DuplicateKey, ex.WriteError.Category);

        duplicate.Id = NewId();
        duplicate.IsActive = false;  // an inactive (cancelled) appointment does not count
        await mongo.Context.Appointments.InsertOneAsync(duplicate, cancellationToken: Ct);
    }

    [Fact]
    public async Task Index_refuses_two_active_appointments_in_one_slot()
    {
        var slot = await StoredSlot(NewId(), Now.AddHours(1));
        await mongo.Context.Appointments.InsertOneAsync(For(slot, NewId()), cancellationToken: Ct);
        var ex = await Assert.ThrowsAsync<MongoWriteException>(() => mongo.Context.Appointments.InsertOneAsync(For(slot, NewId()), cancellationToken: Ct));
        Assert.Equal(ServerErrorCategory.DuplicateKey, ex.WriteError.Category);
    }

    // ------------------------------------------------------------------ queries

    [Fact]
    public async Task HasActiveOnDayAsync_counts_only_active_appointments_of_that_patient_doctor_and_day()
    {
        var repo = new AppointmentRepository(mongo.Context);
        var slot = await StoredSlot(NewId(), Now.AddHours(1));
        var patientId = NewId();
        var appointment = For(slot, patientId, "2030-03-01");
        await mongo.Context.Appointments.InsertOneAsync(appointment, cancellationToken: Ct);

        Assert.True(await repo.HasActiveOnDayAsync(patientId, slot.DoctorId, "2030-03-01"));
        Assert.False(await repo.HasActiveOnDayAsync(patientId, slot.DoctorId, "2030-03-02"));
        Assert.False(await repo.HasActiveOnDayAsync(patientId, NewId(), "2030-03-01"));
        Assert.False(await repo.HasActiveOnDayAsync(NewId(), slot.DoctorId, "2030-03-01"));

        await mongo.Context.Appointments.UpdateOneAsync(a => a.Id == appointment.Id, Builders<Appointment>.Update.Set(a => a.IsActive, false), cancellationToken: Ct);
        Assert.False(await repo.HasActiveOnDayAsync(patientId, slot.DoctorId, "2030-03-01"));
    }

    [Theory]
    [InlineData(0, true), InlineData(15, true), InlineData(-15, true), InlineData(30, false), InlineData(-30, false)]
    public async Task HasActiveOverlapAsync_finds_overlaps_but_not_back_to_back(int offsetMinutes, bool overlaps)
    {
        var repo = new AppointmentRepository(mongo.Context);
        var slot = await StoredSlot(NewId(), Now.AddHours(1));
        var patientId = NewId();
        await mongo.Context.Appointments.InsertOneAsync(For(slot, patientId), cancellationToken: Ct);

        var start = slot.StartUtc.AddMinutes(offsetMinutes);
        Assert.Equal(overlaps, await repo.HasActiveOverlapAsync(patientId, start, start.AddMinutes(30)));
    }

    [Fact]
    public async Task GetForPatientAsync_returns_only_that_patient_earliest_first()
    {
        var repo = new AppointmentRepository(mongo.Context);
        var patientId = NewId();
        var later = For(await StoredSlot(NewId(), Now.AddDays(2)), patientId);
        var sooner = For(await StoredSlot(NewId(), Now.AddDays(1)), patientId);
        await mongo.Context.Appointments.InsertManyAsync([later, sooner, For(await StoredSlot(NewId(), Now.AddDays(1)), NewId())], cancellationToken: Ct);

        Assert.Equal([sooner.Id, later.Id], (await repo.GetForPatientAsync(patientId)).Select(a => a.Id));
    }

    [Fact]
    public async Task GetForDoctorAsync_includes_the_start_and_excludes_the_end_of_the_range()
    {
        var repo = new AppointmentRepository(mongo.Context);
        var doctorId = NewId();
        var atStart = For(await StoredSlot(doctorId, Now), NewId());
        var inside = For(await StoredSlot(doctorId, Now.AddHours(5)), NewId());
        var atEnd = For(await StoredSlot(doctorId, Now.AddDays(1)), NewId());
        await mongo.Context.Appointments.InsertManyAsync([inside, atEnd, atStart], cancellationToken: Ct);

        Assert.Equal([atStart.Id, inside.Id], (await repo.GetForDoctorAsync(doctorId, Now, Now.AddDays(1))).Select(a => a.Id));
    }
}

[Collection("mongo")]
public class SlotRepositoryTests(MongoFixture mongo)
{
    private static string NewId() => ObjectId.GenerateNewId().ToString();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTime Now = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddHours(4), DateTimeKind.Utc);

    private async Task<Slot> Stored(string doctorId, DateTime startUtc, SlotStatus status = SlotStatus.Open)
    {
        var slot = new Slot
        {
            Id = NewId(), DoctorId = doctorId, HospitalId = NewId(), AvailabilityTemplateId = NewId(),
            StartUtc = startUtc, EndUtc = startUtc.AddMinutes(30), Status = status, CreatedAt = Now
        };
        await mongo.Context.Slots.InsertOneAsync(slot, cancellationToken: Ct);
        return slot;
    }

    [Fact]
    public async Task GetOpenForDoctorAsync_returns_open_slots_after_now_and_inside_the_window_earliest_first()
    {
        var repo = new SlotRepository(mongo.Context);
        var doctorId = NewId();
        await Stored(doctorId, Now);                                   // starts exactly now: not listed
        var second = await Stored(doctorId, Now.AddHours(3));
        var first = await Stored(doctorId, Now.AddHours(1));
        await Stored(doctorId, Now.AddHours(2), SlotStatus.Booked);    // not open
        await Stored(doctorId, Now.AddHours(4), SlotStatus.Held);      // not open
        await Stored(doctorId, Now.AddDays(14));                       // at the end of the window: not listed
        await Stored(NewId(), Now.AddHours(1));                        // another doctor

        var open = await repo.GetOpenForDoctorAsync(doctorId, Now, Now.AddDays(14));

        Assert.Equal([first.Id, second.Id], open.Select(s => s.Id));
    }

    [Fact]
    public async Task GetByIdAsync_round_trips_and_unknown_is_null()
    {
        var repo = new SlotRepository(mongo.Context);
        var slot = await Stored(NewId(), Now.AddHours(1));
        Assert.Equivalent(slot, await repo.GetByIdAsync(slot.Id!));
        Assert.Null(await repo.GetByIdAsync(NewId()));
    }
}

[Collection("mongo")]
public class UserRepositoryByIdsTests(MongoFixture mongo)
{
    [Fact]
    public async Task GetByIdsAsync_returns_known_users_and_ignores_unknown_and_malformed_ids()
    {
        var repo = new UserRepository(mongo.Context);
        var a = new User { Name = "A", Email = $"{Guid.NewGuid():N}@test.local", Role = Role.Doctor };
        var b = new User { Name = "B", Email = $"{Guid.NewGuid():N}@test.local", Role = Role.Doctor };
        await repo.CreateAsync(a);
        await repo.CreateAsync(b);

        var found = await repo.GetByIdsAsync([a.Id!, b.Id!, a.Id!, ObjectId.GenerateNewId().ToString(), "not-an-id"]);

        Assert.Equal(new[] { a.Id, b.Id }.Order(), found.Select(u => u.Id).Order());
        Assert.Empty(await repo.GetByIdsAsync([]));
    }
}

/// <summary>Cancelling bookings when a doctor removes a day or a weekly schedule, against real MongoDB.</summary>
[Collection("mongo")]
public class ScheduleChangeRepositoryTests(MongoFixture mongo)
{
    private static string NewId() => ObjectId.GenerateNewId().ToString();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTime Now = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddHours(4), DateTimeKind.Utc);

    private async Task<Slot> StoredSlot(string doctorId, DateTime startUtc, SlotStatus status = SlotStatus.Open, string? templateId = null)
    {
        var slot = new Slot
        {
            Id = NewId(), DoctorId = doctorId, HospitalId = NewId(), AvailabilityTemplateId = templateId ?? NewId(),
            StartUtc = startUtc, EndUtc = startUtc.AddMinutes(30), Status = status, CreatedAt = Now
        };
        await mongo.Context.Slots.InsertOneAsync(slot, cancellationToken: Ct);
        return slot;
    }

    private static Appointment For(Slot slot, string patientId, string clinicDate = "2031-01-01") => new()
    {
        Id = NewId(), SlotId = slot.Id!, PatientId = patientId, PatientName = "Pat", DoctorId = slot.DoctorId, DoctorName = "Dr",
        HospitalId = slot.HospitalId, HospitalName = "Hospital", StartUtc = slot.StartUtc, EndUtc = slot.EndUtc, ClinicDate = clinicDate,
        Status = AppointmentStatus.Booked, IsActive = true, BookedByUserId = patientId, BookedByRole = Role.Patient, CreatedAt = Now
    };

    private async Task<Slot?> SlotNow(string id) => await mongo.Context.Slots.Find(s => s.Id == id).FirstOrDefaultAsync(Ct);

    private async Task<(AppointmentRepository Repo, Slot Slot, Appointment Booking)> Booked(string? patientId = null, string clinicDate = "2031-01-01", int hoursAhead = 2)
    {
        var repo = new AppointmentRepository(mongo.RequireTransactions());
        var slot = await StoredSlot(NewId(), Now.AddHours(hoursAhead));
        var booking = For(slot, patientId ?? NewId(), clinicDate);
        Assert.Equal(BookingWriteResult.Booked, await repo.BookAsync(booking, Now));
        return (repo, slot, booking);
    }

    [Fact]
    public async Task Cancel_with_Block_cancels_the_appointment_and_blocks_its_slot_together()
    {
        var (repo, slot, booking) = await Booked();

        Assert.Equal(CancelWriteResult.Cancelled, await repo.CancelAndReleaseSlotAsync(booking, "Doctor removed the day.", SlotRelease.Block, Now));

        var saved = await repo.GetByIdAsync(booking.Id!);
        Assert.Equal(AppointmentStatus.Cancelled, saved!.Status);
        Assert.False(saved.IsActive);
        Assert.Equal("Doctor removed the day.", saved.CancellationReason);
        Assert.Equal(Now, saved.CancelledAt);
        var after = await SlotNow(slot.Id!);
        Assert.Equal(SlotStatus.Blocked, after!.Status);
        Assert.Null(after.AppointmentId);
    }

    [Fact]
    public async Task Cancel_with_Open_releases_the_slot_for_rebooking()
    {
        var (repo, slot, booking) = await Booked();

        Assert.Equal(CancelWriteResult.Cancelled, await repo.CancelAndReleaseSlotAsync(booking, "Patient cancelled.", SlotRelease.Open, Now));

        var released = await SlotNow(slot.Id!);
        Assert.Equal(SlotStatus.Open, released!.Status);
        Assert.Null(released.AppointmentId);
        Assert.False((await repo.GetByIdAsync(booking.Id!))!.IsActive);
    }

    [Fact]
    public async Task Late_cancellation_records_the_patient_strike_in_the_same_transaction()
    {
        var (repo, _, booking) = await Booked(hoursAhead: 3);
        await mongo.Context.PatientProfiles.InsertOneAsync(new PatientProfile
        {
            Id = booking.PatientId, CreatedAt = Now
        }, cancellationToken: Ct);

        Assert.Equal(CancelWriteResult.Cancelled, await repo.CancelAndReleaseSlotAsync(
            booking, "Patient cancelled late.", SlotRelease.Open, Now,
            enforcePatientChangeCutoff: true, recordLateCancellationStrike: true));

        var profile = await mongo.Context.PatientProfiles.Find(p => p.Id == booking.PatientId).SingleAsync(Ct);
        Assert.Single(profile.BookingPolicyStrikes);
        Assert.Equal(Now, profile.BookingPolicyStrikes[0]);
    }

    [Fact]
    public async Task RescheduleAsync_atomically_moves_appointment_and_releases_original_slot()
    {
        var (repo, originalSlot, booking) = await Booked(hoursAhead: 3);
        var replacement = await StoredSlot(NewId(), Now.AddHours(5));
        booking.SlotId = originalSlot.Id!;
        booking.DoctorId = replacement.DoctorId;
        booking.HospitalId = replacement.HospitalId;
        booking.ClinicDate = "2031-01-02";
        booking.DoctorName = "Replacement doctor";
        booking.HospitalName = "Replacement hospital";

        Assert.Equal(RescheduleWriteResult.Rescheduled, await repo.RescheduleAsync(booking, replacement, Now));

        var saved = await repo.GetByIdAsync(booking.Id!);
        Assert.Equal(replacement.Id, saved!.SlotId);
        Assert.Equal(replacement.StartUtc, saved.StartUtc);
        Assert.Equal("2031-01-02", saved.ClinicDate);
        Assert.Equal(1, saved.RescheduleCount);
        Assert.True(saved.IsActive);
        var oldAfter = await SlotNow(originalSlot.Id!);
        Assert.Equal(SlotStatus.Open, oldAfter!.Status);
        Assert.Null(oldAfter.AppointmentId);
        var newAfter = await SlotNow(replacement.Id!);
        Assert.Equal(SlotStatus.Booked, newAfter!.Status);
        Assert.Equal(booking.Id, newAfter.AppointmentId);
    }

    [Fact]
    public async Task Doctor_leave_reschedule_blocks_the_original_slot_instead_of_reopening_it()
    {
        var (repo, originalSlot, booking) = await Booked(hoursAhead: 1);
        var replacement = await StoredSlot(NewId(), Now.AddHours(5));
        booking.SlotId = originalSlot.Id!;
        booking.DoctorId = replacement.DoctorId;
        booking.HospitalId = replacement.HospitalId;
        booking.ClinicDate = "2031-01-02";
        booking.DoctorName = "Replacement doctor";
        booking.HospitalName = "Replacement hospital";

        Assert.Equal(RescheduleWriteResult.Rescheduled,
            await repo.RescheduleAsync(booking, replacement, Now, blockOriginalSlot: true));

        var oldAfter = await SlotNow(originalSlot.Id!);
        Assert.Equal(SlotStatus.Blocked, oldAfter!.Status);
        Assert.Null(oldAfter.AppointmentId);
        Assert.Equal(SlotStatus.Booked, (await SlotNow(replacement.Id!))!.Status);
    }

    [Fact]
    public async Task RescheduleAsync_enforces_the_two_reschedule_limit_atomically()
    {
        var (repo, originalSlot, booking) = await Booked(hoursAhead: 3);
        await mongo.Context.Appointments.UpdateOneAsync(a => a.Id == booking.Id,
            MongoDB.Driver.Builders<Appointment>.Update.Set(a => a.RescheduleCount, 2), cancellationToken: Ct);
        var replacement = await StoredSlot(NewId(), Now.AddHours(5));

        Assert.Equal(RescheduleWriteResult.RescheduleLimitReached, await repo.RescheduleAsync(booking, replacement, Now));
        Assert.Equal(originalSlot.Id, (await repo.GetByIdAsync(booking.Id!))!.SlotId);
        Assert.Equal(SlotStatus.Open, (await SlotNow(replacement.Id!))!.Status);
    }

    [Fact]
    public async Task RescheduleAsync_rolls_back_if_replacement_slot_is_unavailable()
    {
        var (repo, originalSlot, booking) = await Booked(hoursAhead: 3);
        var replacement = await StoredSlot(NewId(), Now.AddHours(5), SlotStatus.Booked);

        Assert.Equal(RescheduleWriteResult.SlotTaken, await repo.RescheduleAsync(booking, replacement, Now));
        var saved = await repo.GetByIdAsync(booking.Id!);
        Assert.Equal(originalSlot.Id, saved!.SlotId);
        Assert.Equal(0, saved.RescheduleCount);
        Assert.Equal(SlotStatus.Booked, (await SlotNow(originalSlot.Id!))!.Status);
    }

    [Fact]
    public async Task A_blocked_slot_can_never_be_booked_again()
    {
        var (repo, slot, booking) = await Booked();
        await repo.CancelAndReleaseSlotAsync(booking, "removed", SlotRelease.Block, Now);

        Assert.Equal(BookingWriteResult.SlotTaken, await repo.BookAsync(For(slot, NewId()), Now));
    }

    [Fact]
    public async Task Cancel_with_Delete_removes_the_slot()
    {
        var (repo, slot, booking) = await Booked();
        Assert.Equal(CancelWriteResult.Cancelled, await repo.CancelAndReleaseSlotAsync(booking, "removed", SlotRelease.Delete, Now));
        Assert.Null(await SlotNow(slot.Id!));
    }

    [Fact]
    public async Task Cancelling_twice_changes_nothing_the_second_time()
    {
        var (repo, slot, booking) = await Booked();
        await repo.CancelAndReleaseSlotAsync(booking, "first", SlotRelease.Block, Now);

        Assert.Equal(CancelWriteResult.AlreadyInactive, await repo.CancelAndReleaseSlotAsync(booking, "second", SlotRelease.Delete, Now));
        Assert.Equal("first", (await repo.GetByIdAsync(booking.Id!))!.CancellationReason);
        Assert.NotNull(await SlotNow(slot.Id!));   // the second call did not delete the slot
    }

    [Fact]
    public async Task After_a_cancellation_the_patient_can_book_that_doctor_that_day_again()
    {
        var patientId = NewId();
        var (repo, slot, booking) = await Booked(patientId, "2031-02-02");
        await repo.CancelAndReleaseSlotAsync(booking, "removed", SlotRelease.Block, Now);

        var other = await StoredSlot(slot.DoctorId, Now.AddHours(3));
        Assert.Equal(BookingWriteResult.Booked, await repo.BookAsync(For(other, patientId, "2031-02-02"), Now));
    }

    [Fact]
    public async Task On_a_standalone_server_cancelling_reports_that_transactions_are_unsupported()
    {
        var context = mongo.Context;
        Assert.SkipWhen(mongo.SupportsTransactions, "The test server is a replica set, so transactions are supported.");
        var slot = await StoredSlot(NewId(), Now.AddHours(1), SlotStatus.Booked);
        var booking = For(slot, NewId());
        await context.Appointments.InsertOneAsync(booking, cancellationToken: Ct);

        Assert.Equal(CancelWriteResult.TransactionsUnsupported,
            await new AppointmentRepository(context).CancelAndReleaseSlotAsync(booking, "x", SlotRelease.Block, Now));
        Assert.True((await new AppointmentRepository(context).GetByIdAsync(booking.Id!))!.IsActive);
    }

    [Fact]
    public async Task GetActiveForDoctorAsync_and_GetActiveBySlotIdsAsync_return_only_active_bookings()
    {
        var repo = new AppointmentRepository(mongo.Context);
        var doctorId = NewId();
        var active = For(await StoredSlot(doctorId, Now.AddHours(1)), NewId());
        var inactive = For(await StoredSlot(doctorId, Now.AddHours(2)), NewId());
        inactive.IsActive = false;
        var later = For(await StoredSlot(doctorId, Now.AddDays(2)), NewId());
        await mongo.Context.Appointments.InsertManyAsync([active, inactive, later], cancellationToken: Ct);

        Assert.Equal([active.Id], (await repo.GetActiveForDoctorAsync(doctorId, Now, Now.AddDays(1))).Select(a => a.Id));
        Assert.Equal([active.Id], (await repo.GetActiveBySlotIdsAsync([active.SlotId, inactive.SlotId])).Select(a => a.Id));
        Assert.Empty(await repo.GetActiveBySlotIdsAsync([]));
    }

    [Fact]
    public async Task BlockUnbookedAsync_blocks_open_and_held_slots_inside_the_range_but_never_booked_ones()
    {
        var repo = new SlotRepository(mongo.Context);
        var doctorId = NewId();
        var open = await StoredSlot(doctorId, Now.AddHours(1));
        var held = await StoredSlot(doctorId, Now.AddHours(2), SlotStatus.Held);
        var booked = await StoredSlot(doctorId, Now.AddHours(3), SlotStatus.Booked);
        var atEnd = await StoredSlot(doctorId, Now.AddHours(5));          // starts exactly at the end: outside
        var atStart = await StoredSlot(doctorId, Now);                    // starts exactly at the start: outside
        var otherDoctor = await StoredSlot(NewId(), Now.AddHours(1));

        Assert.Equal(2, await repo.BlockUnbookedAsync(doctorId, Now, Now.AddHours(5)));

        Assert.Equal(SlotStatus.Blocked, (await SlotNow(open.Id!))!.Status);
        Assert.Equal(SlotStatus.Blocked, (await SlotNow(held.Id!))!.Status);
        Assert.Equal(SlotStatus.Booked, (await SlotNow(booked.Id!))!.Status);
        Assert.Equal(SlotStatus.Open, (await SlotNow(atEnd.Id!))!.Status);
        Assert.Equal(SlotStatus.Open, (await SlotNow(atStart.Id!))!.Status);
        Assert.Equal(SlotStatus.Open, (await SlotNow(otherDoctor.Id!))!.Status);
    }

    [Fact]
    public async Task DeleteUnbookedFromTemplateAsync_keeps_booked_and_past_slots()
    {
        var repo = new SlotRepository(mongo.Context);
        var templateId = NewId();
        var doctorId = NewId();
        var future = await StoredSlot(doctorId, Now.AddHours(1), templateId: templateId);
        var blocked = await StoredSlot(doctorId, Now.AddHours(2), SlotStatus.Blocked, templateId);
        var booked = await StoredSlot(doctorId, Now.AddHours(3), SlotStatus.Booked, templateId);
        var past = await StoredSlot(doctorId, Now.AddHours(-3), templateId: templateId);

        Assert.Equal(2, await repo.DeleteUnbookedFromTemplateAsync(templateId, Now));

        Assert.Null(await SlotNow(future.Id!));
        Assert.Null(await SlotNow(blocked.Id!));
        Assert.NotNull(await SlotNow(booked.Id!));
        Assert.NotNull(await SlotNow(past.Id!));
        Assert.Equal([booked.Id], (await repo.GetFromTemplateAsync(templateId, Now)).Select(s => s.Id));
    }

    [Fact]
    public async Task GetVisibleForDoctorAsync_lists_open_held_and_booked_but_not_removed_slots()
    {
        var repo = new SlotRepository(mongo.Context);
        var doctorId = NewId();
        var open = await StoredSlot(doctorId, Now.AddHours(1));
        var booked = await StoredSlot(doctorId, Now.AddHours(2), SlotStatus.Booked);
        var held = await StoredSlot(doctorId, Now.AddHours(3), SlotStatus.Held);
        await StoredSlot(doctorId, Now.AddHours(4), SlotStatus.Blocked);
        await StoredSlot(doctorId, Now.AddHours(-1), SlotStatus.Booked);

        Assert.Equal([open.Id, booked.Id, held.Id], (await repo.GetVisibleForDoctorAsync(doctorId, Now, Now.AddDays(1))).Select(s => s.Id));
    }

    [Fact]
    public async Task Template_DeleteAsync_only_deletes_the_doctors_own_template()
    {
        var repo = new AvailabilityTemplateRepository(mongo.Context);
        var doctorId = NewId();
        var template = new AvailabilityTemplate { DoctorId = doctorId, HospitalId = NewId(), DayOfWeek = DayOfWeek.Monday, CreatedAt = Now };
        await repo.CreateAsync(template);

        Assert.False(await repo.DeleteAsync(template.Id!, NewId()));
        Assert.NotNull(await repo.GetByIdAsync(template.Id!));
        Assert.True(await repo.DeleteAsync(template.Id!, doctorId));
        Assert.Null(await repo.GetByIdAsync(template.Id!));
    }

    [Fact]
    public async Task Notification_GetUnreadAsync_returns_only_unread_of_that_kind_newest_first()
    {
        var repo = new NotificationRepository(mongo.Context);
        var userId = NewId();
        Notification Note(string title, NotificationCategory category, int minutesAgo, bool read = false) => new()
        {
            RecipientUserId = userId, Category = category, Title = title, Message = "m", IsRead = read, CreatedAt = Now.AddMinutes(-minutesAgo)
        };
        var older = Note("Appointment cancelled", NotificationCategory.Appointment, 30);
        var newer = Note("Appointment cancelled", NotificationCategory.Appointment, 5);
        await mongo.Context.Notifications.InsertManyAsync(
        [
            older, newer,
            Note("Appointment cancelled", NotificationCategory.Appointment, 1, read: true),
            Note("Appointment booked", NotificationCategory.Appointment, 1),
            Note("Appointment cancelled", NotificationCategory.System, 1)
        ], cancellationToken: Ct);

        var unread = await repo.GetUnreadAsync(userId, NotificationCategory.Appointment, "Appointment cancelled");

        Assert.Equal([newer.Id, older.Id], unread.Select(n => n.Id));
    }

    // ------------------------------------------------------------------ F11 – deterministic No-show repository integration tests

    private static Appointment NoShowAppointment(DateTime startUtc,
        AppointmentStatus status = AppointmentStatus.Booked, bool isActive = true)
    {
        var patientId = NewId();
        return new Appointment
        {
            Id = NewId(), SlotId = NewId(), PatientId = patientId, PatientName = "No-show patient",
            DoctorId = NewId(), DoctorName = "No-show doctor", HospitalId = NewId(), HospitalName = "Test hospital",
            StartUtc = startUtc, EndUtc = startUtc.AddMinutes(30), ClinicDate = startUtc.AddHours(6).ToString("yyyy-MM-dd"),
            Status = status, IsActive = isActive, BookedByUserId = patientId, BookedByRole = Role.Patient,
            CreatedAt = Now
        };
    }

    [Fact]
    public async Task MarkOverdueNoShows_marks_booked_and_confirmed_at_or_before_exact_cutoff_only()
    {
        var repo = new AppointmentRepository(mongo.Context);
        var cutoff = DateTime.SpecifyKind(Now.AddHours(-1), DateTimeKind.Utc);
        var bookedAtBoundary = NoShowAppointment(cutoff, AppointmentStatus.Booked);
        var confirmedBeforeBoundary = NoShowAppointment(cutoff.AddMinutes(-5), AppointmentStatus.Confirmed);
        var notYetEligible = NoShowAppointment(cutoff.AddMilliseconds(1), AppointmentStatus.Booked);
        var checkedIn = NoShowAppointment(cutoff.AddMinutes(-10), AppointmentStatus.CheckedIn);
        var inConsultation = NoShowAppointment(cutoff.AddMinutes(-20), AppointmentStatus.InConsultation);
        var inactiveBooked = NoShowAppointment(cutoff.AddMinutes(-20), AppointmentStatus.Booked, isActive: false);
        var cancelled = NoShowAppointment(cutoff.AddMinutes(-20), AppointmentStatus.Cancelled);
        var completed = NoShowAppointment(cutoff.AddMinutes(-20), AppointmentStatus.Completed);
        var appointments = new[] { bookedAtBoundary, confirmedBeforeBoundary, notYetEligible, checkedIn,
            inConsultation, inactiveBooked, cancelled, completed };
        await mongo.Context.Appointments.InsertManyAsync(appointments, cancellationToken: Ct);

        var changed = await repo.MarkOverdueNoShowsAsync(cutoff, Now);

        Assert.Equal(2, changed.Count);
        Assert.Contains(changed, a => a.Id == bookedAtBoundary.Id);
        Assert.Contains(changed, a => a.Id == confirmedBeforeBoundary.Id);
        var appointmentIds = appointments.Select(a => a.Id).ToArray();
        var stored = await mongo.Context.Appointments.Find(a => appointmentIds.Contains(a.Id)).ToListAsync(Ct);
        Assert.Equal(AppointmentStatus.NoShow, stored.Single(a => a.Id == bookedAtBoundary.Id).Status);
        Assert.Equal(AppointmentStatus.NoShow, stored.Single(a => a.Id == confirmedBeforeBoundary.Id).Status);
        Assert.Equal(Now, stored.Single(a => a.Id == bookedAtBoundary.Id).UpdatedAt);
        Assert.Equal(Now, stored.Single(a => a.Id == confirmedBeforeBoundary.Id).UpdatedAt);
        Assert.False(stored.Single(a => a.Id == bookedAtBoundary.Id).IsActive);
        Assert.Equal(AppointmentStatus.Booked, stored.Single(a => a.Id == notYetEligible.Id).Status);
        Assert.Equal(AppointmentStatus.CheckedIn, stored.Single(a => a.Id == checkedIn.Id).Status);
        Assert.Equal(AppointmentStatus.InConsultation, stored.Single(a => a.Id == inConsultation.Id).Status);
        Assert.Equal(AppointmentStatus.Booked, stored.Single(a => a.Id == inactiveBooked.Id).Status);
        Assert.Equal(AppointmentStatus.Cancelled, stored.Single(a => a.Id == cancelled.Id).Status);
        Assert.Equal(AppointmentStatus.Completed, stored.Single(a => a.Id == completed.Id).Status);
    }

    [Fact]
    public async Task Concurrent_No_show_workers_can_claim_an_appointment_only_once()
    {
        var cutoff = DateTime.SpecifyKind(Now.AddHours(-1), DateTimeKind.Utc);
        var appointment = NoShowAppointment(cutoff, AppointmentStatus.Confirmed);
        await mongo.Context.Appointments.InsertOneAsync(appointment, cancellationToken: Ct);
        var firstRepository = new AppointmentRepository(mongo.Context);
        var secondRepository = new AppointmentRepository(mongo.Context);

        var results = await Task.WhenAll(
            firstRepository.MarkOverdueNoShowsAsync(cutoff, Now),
            secondRepository.MarkOverdueNoShowsAsync(cutoff, Now));

        Assert.Equal(1, results.Sum(result => result.Count));
        var stored = await mongo.Context.Appointments.Find(a => a.Id == appointment.Id).SingleAsync(Ct);
        Assert.Equal(AppointmentStatus.NoShow, stored.Status);
        Assert.False(stored.IsActive);
        Assert.Equal(Now, stored.UpdatedAt);
    }

}
