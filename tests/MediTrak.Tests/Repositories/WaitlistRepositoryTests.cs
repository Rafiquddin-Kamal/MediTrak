using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace MediTrack.Tests.Repositories;

/// <summary>F5 against real MongoDB: line order, unique indexes, and the hold / accept / release transactions.</summary>
[Collection("mongo")]
public class WaitlistRepositoryTests(MongoFixture mongo)
{
    private const string Day = "2031-01-01";
    private static readonly DateTime Now = new(2031, 1, 1, 2, 0, 0, DateTimeKind.Utc);
    private static string NewId() => ObjectId.GenerateNewId().ToString();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<Slot> StoredSlot(SlotStatus status, DateTime? heldUntil = null, int minutesAhead = 300, string? doctorId = null)
    {
        var slot = new Slot
        {
            Id = NewId(), DoctorId = doctorId ?? NewId(), HospitalId = NewId(), AvailabilityTemplateId = NewId(), HeldUntil = heldUntil,
            StartUtc = Now.AddMinutes(minutesAhead), EndUtc = Now.AddMinutes(minutesAhead + 30), Status = status, CreatedAt = Now
        };
        await mongo.Context.Slots.InsertOneAsync(slot, cancellationToken: Ct);
        return slot;
    }

    private static WaitlistEntry Entry(string doctorId, int minutesAgo = 10, string? patientId = null, string day = Day) => new()
    {
        Id = NewId(), PatientId = patientId ?? NewId(), DoctorId = doctorId, DoctorName = "Dr", ClinicDate = day, JoinedAt = Now.AddMinutes(-minutesAgo)
    };

    private static Appointment For(Slot slot, string patientId) => new()
    {
        Id = NewId(), SlotId = slot.Id!, PatientId = patientId, PatientName = "Pat", DoctorId = slot.DoctorId, DoctorName = "Dr",
        HospitalId = slot.HospitalId, HospitalName = "H", StartUtc = slot.StartUtc, EndUtc = slot.EndUtc, ClinicDate = Day,
        Status = AppointmentStatus.Booked, IsActive = true, BookedByUserId = patientId, BookedByRole = Role.Patient, CreatedAt = Now
    };

    private async Task<Slot> Reload(Slot slot) => await mongo.Context.Slots.Find(s => s.Id == slot.Id).SingleAsync(Ct);
    private async Task<WaitlistEntry> Reload(WaitlistEntry e) => await mongo.Context.WaitlistEntries.Find(x => x.Id == e.Id).SingleAsync(Ct);

    private async Task<(WaitlistRepository Repo, Slot Slot, WaitlistEntry Entry)> Offered()
    {
        var repo = new WaitlistRepository(mongo.RequireTransactions());
        var slot = await StoredSlot(SlotStatus.Held, Now);
        var entry = Entry(slot.DoctorId);
        Assert.True(await repo.AddAsync(entry));
        Assert.Equal(WaitlistOfferResult.Offered, await repo.OfferAsync(entry.Id!, slot, "H", Now.AddMinutes(15), Now));
        return (repo, slot, entry);
    }

    [Fact]
    public async Task Waiting_entries_are_returned_in_line_order_for_that_doctor_and_day_only()
    {
        var repo = new WaitlistRepository(mongo.Context);
        var doctor = NewId();
        var tieA = Entry(doctor, 5);
        var tieB = Entry(doctor, 5);
        var first = Entry(doctor, 20);
        foreach (var e in new[] { tieB, tieA, first, Entry(doctor, 30, day: "2031-01-02"), Entry(NewId(), 40) })
            Assert.True(await repo.AddAsync(e));

        Assert.Equal([first.Id, tieA.Id, tieB.Id], (await repo.GetWaitingAsync(doctor, Day)).Select(e => e.Id));
    }

    [Fact]
    public async Task A_patient_is_in_line_once_but_can_rejoin_after_leaving()
    {
        var repo = new WaitlistRepository(mongo.Context);
        var (doctor, patient) = (NewId(), NewId());
        var entry = Entry(doctor, 5, patient);
        Assert.True(await repo.AddAsync(entry));
        Assert.False(await repo.AddAsync(Entry(doctor, 1, patient)));

        Assert.True(await repo.TryEndAsync(entry, WaitlistStatus.Left, Now));
        Assert.False(await repo.TryEndAsync(entry, WaitlistStatus.Left, Now));
        Assert.True(await repo.AddAsync(Entry(doctor, 1, patient)));
    }

    [Fact]
    public async Task Simultaneous_offers_of_one_slot_reach_exactly_one_patient()
    {
        var repo = new WaitlistRepository(mongo.RequireTransactions());
        var slot = await StoredSlot(SlotStatus.Held, Now);
        var entries = Enumerable.Range(0, 4).Select(_ => Entry(slot.DoctorId)).ToList();
        foreach (var e in entries) await repo.AddAsync(e);

        var results = await Task.WhenAll(entries.Select(e => repo.OfferAsync(e.Id!, slot, "H", Now.AddMinutes(15), Now)));

        Assert.Single(results, WaitlistOfferResult.Offered);
        Assert.Single(await repo.GetOfferedAsync(slot.DoctorId));
        Assert.Equal(3, (await repo.GetWaitingAsync(slot.DoctorId, Day)).Count);
        Assert.Equal(Now.AddMinutes(15), (await Reload(slot)).HeldUntil);
    }

    [Fact]
    public async Task An_offer_to_someone_who_left_rolls_the_hold_back()
    {
        var repo = new WaitlistRepository(mongo.RequireTransactions());
        var slot = await StoredSlot(SlotStatus.Held, Now);
        var entry = Entry(slot.DoctorId);
        await repo.AddAsync(entry);
        await repo.TryEndAsync(entry, WaitlistStatus.Left, Now);

        Assert.Equal(WaitlistOfferResult.EntryUnavailable, await repo.OfferAsync(entry.Id!, slot, "H", Now.AddMinutes(15), Now));
        Assert.Equal(Now, (await Reload(slot)).HeldUntil);
    }

    [Fact]
    public async Task Simultaneous_accepts_book_the_slot_once()
    {
        var (repo, slot, entry) = await Offered();
        var results = await Task.WhenAll(Enumerable.Range(0, 4)
            .Select(_ => repo.AcceptAsync(entry.Id!, For(slot, entry.PatientId), Now.AddMinutes(1))));

        Assert.Single(results, BookingWriteResult.Booked);
        var booking = await mongo.Context.Appointments.Find(a => a.SlotId == slot.Id).SingleAsync(Ct);
        var saved = await Reload(slot);
        Assert.Equal(SlotStatus.Booked, saved.Status);
        Assert.Null(saved.HeldUntil);
        Assert.Equal(booking.Id, saved.AppointmentId);
        var after = await Reload(entry);
        Assert.Equal(WaitlistStatus.Accepted, after.Status);
        Assert.False(after.IsActive);
        Assert.Equal(booking.Id, after.AppointmentId);
    }

    [Fact]
    public async Task The_database_refuses_an_accept_at_15_minutes_or_by_someone_else()
    {
        var (repo, slot, entry) = await Offered();
        Assert.Equal(BookingWriteResult.SlotTaken, await repo.AcceptAsync(entry.Id!, For(slot, entry.PatientId), Now.AddMinutes(15)));
        Assert.Equal(BookingWriteResult.SlotTaken, await repo.AcceptAsync(entry.Id!, For(slot, NewId()), Now.AddMinutes(1)));
        Assert.Equal(BookingWriteResult.Booked, await repo.AcceptAsync(entry.Id!, For(slot, entry.PatientId), Now.AddMinutes(15).AddSeconds(-1)));
    }

    [Fact]
    public async Task An_accept_that_breaks_the_one_per_day_index_changes_nothing()
    {
        var (repo, slot, entry) = await Offered();
        var other = await StoredSlot(SlotStatus.Open, doctorId: slot.DoctorId, minutesAhead: 400);
        Assert.Equal(BookingWriteResult.Booked, await new AppointmentRepository(mongo.Context).BookAsync(For(other, entry.PatientId), Now));

        Assert.Equal(BookingWriteResult.DuplicateDay, await repo.AcceptAsync(entry.Id!, For(slot, entry.PatientId), Now.AddMinutes(1)));
        Assert.Equal(WaitlistStatus.Offered, (await Reload(entry)).Status);
        Assert.Equal(SlotStatus.Held, (await Reload(slot)).Status);
    }

    [Fact]
    public async Task Returning_an_offer_keeps_the_place_in_line()
    {
        var (repo, _, entry) = await Offered();
        var offered = await Reload(entry);
        Assert.True(await repo.ReturnToWaitingAsync(offered, Now));
        var after = await Reload(entry);
        Assert.Equal(WaitlistStatus.Waiting, after.Status);
        Assert.Equal(entry.JoinedAt, after.JoinedAt);
        Assert.Null(after.OfferedSlotId);
        Assert.False(await repo.ReturnToWaitingAsync(offered, Now));
    }

    [Fact]
    public async Task Only_waiting_entries_of_past_days_are_closed()
    {
        var repo = new WaitlistRepository(mongo.Context);
        var past = Entry(NewId(), day: "2001-01-01");
        var today = Entry(NewId(), day: "2001-01-02");
        await repo.AddAsync(past);
        await repo.AddAsync(today);
        Assert.Equal(1, await repo.CloseWaitingBeforeAsync("2001-01-02", Now));
        Assert.Equal(WaitlistStatus.Closed, (await Reload(past)).Status);
        Assert.Equal(WaitlistStatus.Waiting, (await Reload(today)).Status);
    }

    // ------------------------------------------------------------------ slot holds

    [Fact]
    public async Task Holds_are_listed_and_reopened_only_when_they_match()
    {
        var slots = new SlotRepository(mongo.Context);
        var lapsed = await StoredSlot(SlotStatus.Held, Now);
        var running = await StoredSlot(SlotStatus.Held, Now.AddMilliseconds(1));

        var found = (await slots.GetLapsedHoldsAsync(Now)).Select(s => s.Id).ToList();
        Assert.Contains(lapsed.Id, found);
        Assert.DoesNotContain(running.Id, found);

        Assert.False(await slots.ReopenHeldAsync(lapsed.Id!, Now.AddMinutes(15)));
        Assert.True(await slots.ReopenHeldAsync(lapsed.Id!, Now));
        Assert.Equal(SlotStatus.Open, (await Reload(lapsed)).Status);
        Assert.Null((await Reload(lapsed)).HeldUntil);

        Assert.False(await slots.EndHoldAsync(running.Id!, Now, Now));
        Assert.True(await slots.EndHoldAsync(running.Id!, Now.AddMilliseconds(1), Now));
        Assert.Equal(Now, (await Reload(running)).HeldUntil);
    }

    // ------------------------------------------------------------------ releasing a slot (F3 transactions)

    [Theory]
    [InlineData(true, 300, SlotStatus.Held)]     // someone is waiting
    [InlineData(false, 300, SlotStatus.Open)]    // nobody is waiting
    [InlineData(true, 15, SlotStatus.Open)]      // too close to the start for a full hold
    public async Task Cancelling_holds_the_slot_only_for_a_waitlist(bool waiting, int minutesAhead, SlotStatus expected)
    {
        var repo = new AppointmentRepository(mongo.RequireTransactions());
        var slot = await StoredSlot(SlotStatus.Open, minutesAhead: minutesAhead);
        var booking = For(slot, NewId());
        await repo.BookAsync(booking, Now);
        if (waiting) await new WaitlistRepository(mongo.Context).AddAsync(Entry(slot.DoctorId));

        Assert.Equal(CancelWriteResult.Cancelled, await repo.CancelAndReleaseSlotAsync(booking, "x", SlotRelease.Open, Now));

        var after = await Reload(slot);
        Assert.Equal(expected, after.Status);
        Assert.Equal(expected == SlotStatus.Held ? Now : null, after.HeldUntil);
        Assert.Null(after.AppointmentId);
    }

    [Fact]
    public async Task Cancelling_with_Block_ignores_the_waitlist()
    {
        var repo = new AppointmentRepository(mongo.RequireTransactions());
        var slot = await StoredSlot(SlotStatus.Open);
        var booking = For(slot, NewId());
        await repo.BookAsync(booking, Now);
        await new WaitlistRepository(mongo.Context).AddAsync(Entry(slot.DoctorId));
        await repo.CancelAndReleaseSlotAsync(booking, "x", SlotRelease.Block, Now);
        Assert.Equal(SlotStatus.Blocked, (await Reload(slot)).Status);
    }

    [Theory]
    [InlineData(true), InlineData(false)]
    public async Task Rescheduling_to_another_doctor_holds_the_old_slot_for_the_old_doctors_waitlist(bool oldDoctorHasWaitlist)
    {
        var repo = new AppointmentRepository(mongo.RequireTransactions());
        var oldSlot = await StoredSlot(SlotStatus.Open);
        var newSlot = await StoredSlot(SlotStatus.Open, minutesAhead: 400);
        var booking = For(oldSlot, NewId());
        await repo.BookAsync(booking, Now);
        await new WaitlistRepository(mongo.Context).AddAsync(Entry(oldDoctorHasWaitlist ? oldSlot.DoctorId : newSlot.DoctorId));
        booking.DoctorId = newSlot.DoctorId;   // AppointmentService passes the replacement's details
        booking.HospitalId = newSlot.HospitalId;

        Assert.Equal(RescheduleWriteResult.Rescheduled, await repo.RescheduleAsync(booking, newSlot, Now));

        Assert.Equal(oldDoctorHasWaitlist ? SlotStatus.Held : SlotStatus.Open, (await Reload(oldSlot)).Status);
        Assert.Equal(SlotStatus.Booked, (await Reload(newSlot)).Status);
    }
}
