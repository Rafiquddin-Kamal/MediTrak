using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;
using NSubstitute;

namespace MediTrack.Tests.Repositories;

/// <summary>F14 against real MongoDB: one reminder per start time, and the patient wins a race with the worker.</summary>
[Collection("mongo")]
public class ReminderRepositoryTests(MongoFixture mongo)
{
    private static string NewId() => ObjectId.GenerateNewId().ToString();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    /// <summary>Its own year, so a worker pass sees no other test's appointments.</summary>
    private static readonly DateTime Now = new(2036, 1, 1, 4, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Stale = Now.AddMinutes(-5);

    private static Appointment Visit(DateTime start) => new()
    {
        Id = NewId(), SlotId = NewId(), PatientId = NewId(), PatientName = "Pat", DoctorId = NewId(), DoctorName = "Dr",
        HospitalId = NewId(), HospitalName = "H", StartUtc = start, EndUtc = start.AddMinutes(30), ClinicDate = start.AddHours(6).ToString("yyyy-MM-dd"),
        Status = AppointmentStatus.Booked, IsActive = true, BookedByUserId = NewId(), BookedByRole = Role.Patient, CreatedAt = Now
    };

    private async Task<(AppointmentRepository Repo, Appointment Visit)> Booked(DateTime start)
    {
        var repo = new AppointmentRepository(mongo.RequireTransactions());
        var visit = Visit(start);
        await mongo.Context.Slots.InsertOneAsync(new Slot
        {
            Id = visit.SlotId, DoctorId = visit.DoctorId, HospitalId = visit.HospitalId, AvailabilityTemplateId = NewId(),
            StartUtc = visit.StartUtc, EndUtc = visit.EndUtc, Status = SlotStatus.Open, CreatedAt = Now
        }, cancellationToken: Ct);
        Assert.Equal(BookingWriteResult.Booked, await repo.BookAsync(visit, start.AddDays(-3)));
        return (repo, visit);
    }

    private ReminderService Service(INotificationService notifications, DateTime now) => new(new ReminderRepository(mongo.Context),
        new AppointmentRepository(mongo.Context), new DoctorLeaveRepository(mongo.Context), notifications,
        Substitute.For<IWaitlistService>(), new ClinicTime("Asia/Dhaka"), new FixedClock(now), NullLogger<ReminderService>.Instance);

    private static INotificationService Inbox()
    {
        var inbox = Substitute.For<INotificationService>();
        inbox.SendAsync(default!, default, default!, default!, default).ReturnsForAnyArgs(_ => new Notification { Id = NewId() });
        return inbox;
    }

    private Task<Slot> SlotOf(Appointment a) => mongo.Context.Slots.Find(s => s.Id == a.SlotId).SingleAsync(Ct);

    [Fact]
    public async Task Of_simultaneous_claims_exactly_one_wins()
    {
        var repo = new ReminderRepository(mongo.Context);
        var visit = Visit(Now.AddHours(20));
        var claims = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => repo.TryClaimAsync(visit, Stale, Now)));

        var claim = Assert.Single(claims, c => c is not null)!;
        Assert.Equal((visit.Id, visit.PatientId, visit.StartUtc, ReminderStatus.Pending),
            (claim.AppointmentId, claim.PatientId, claim.StartUtc, claim.Status));
        Assert.Single(await repo.GetForAppointmentsAsync([visit.Id!]));
    }

    [Fact]
    public async Task An_unsent_claim_is_retried_after_five_minutes_and_a_sent_one_never()
    {
        var repo = new ReminderRepository(mongo.Context);
        var visit = Visit(Now.AddHours(20));
        Assert.NotNull(await repo.TryClaimAsync(visit, Stale, Now));
        Assert.Null(await repo.TryClaimAsync(visit, Now.AddMilliseconds(-1), Now.AddMinutes(4)));

        var again = await repo.TryClaimAsync(visit, Now, Now.AddMinutes(5));
        Assert.NotNull(again);
        Assert.True(await repo.MarkSentAsync(again.Id!, NewId(), Now));
        Assert.False(await repo.MarkSentAsync(again.Id!, NewId(), Now));
        Assert.Null(await repo.TryClaimAsync(visit, Now.AddDays(1), Now.AddDays(1)));
    }

    [Theory]
    [InlineData(ReminderStatus.Cancelled, true), InlineData(ReminderStatus.Confirmed, true), InlineData(ReminderStatus.AutoCancelled, false)]
    public async Task A_visit_moved_back_to_the_same_time_is_reminded_again(ReminderStatus closed, bool expected)
    {
        var repo = new ReminderRepository(mongo.Context);
        var visit = Visit(Now.AddHours(20));
        var first = await repo.TryClaimAsync(visit, Stale, Now);
        await repo.MarkSentAsync(first!.Id!, NewId(), Now);
        Assert.True(await repo.CloseAsync(first.Id!, closed, Now));
        Assert.False(await repo.CloseAsync(first.Id!, closed, Now));
        Assert.DoesNotContain(await repo.GetOpenAsync(), r => r.Id == first.Id);

        var second = await repo.TryClaimAsync(visit, Stale, Now);
        Assert.Equal(expected, second is not null);
        if (second is not null) Assert.Equal((null, null, null), (second.SentAt, second.ClosedAt, second.NotificationId));
    }

    [Fact]
    public async Task Only_active_unconfirmed_visits_in_the_window_are_due()
    {
        var from = new DateTime(2037, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var until = from.AddHours(1);
        var (atStart, inside, atEnd, after) = (Visit(from), Visit(from.AddMinutes(1)), Visit(until), Visit(until.AddSeconds(1)));
        var confirmed = Visit(from.AddMinutes(2)); confirmed.Status = AppointmentStatus.Confirmed;
        var inactive = Visit(from.AddMinutes(3)); inactive.IsActive = false;
        await mongo.Context.Appointments.InsertManyAsync([after, atEnd, inside, atStart, confirmed, inactive], cancellationToken: Ct);

        var due = await new AppointmentRepository(mongo.Context).GetUnconfirmedStartingAsync(from, until);
        Assert.Equal([inside.Id, atEnd.Id], due.Select(a => a.Id));
    }

    [Fact]
    public async Task Two_workers_together_send_one_reminder_and_cancel_once()
    {
        var start = new DateTime(2038, 1, 2, 4, 0, 0, DateTimeKind.Utc);
        var (repo, visit) = await Booked(start);
        var inbox = Inbox();

        var sent = await Task.WhenAll(Service(inbox, start.AddHours(-20)).ProcessAsync(Ct), Service(inbox, start.AddHours(-20)).ProcessAsync(Ct));
        Assert.Equal(1, sent.Sum(r => r.Sent));
        await inbox.Received(1).SendAsync(visit.PatientId, NotificationCategory.Appointment, ReminderService.ReminderTitle, Arg.Any<string>(), Arg.Any<string?>());

        var cancelled = await Task.WhenAll(Service(inbox, start.AddHours(-2)).ProcessAsync(Ct), Service(inbox, start.AddHours(-2)).ProcessAsync(Ct));
        Assert.Equal(1, cancelled.Sum(r => r.AutoCancelled));
        Assert.Equal(AppointmentStatus.Cancelled, (await repo.GetByIdAsync(visit.Id!))!.Status);
        Assert.Equal(SlotStatus.Open, (await SlotOf(visit)).Status);
        Assert.Null(await mongo.Context.PatientProfiles.Find(p => p.Id == visit.PatientId).FirstOrDefaultAsync(Ct));   // no strike
    }

    [Fact]
    public async Task A_moved_visit_gets_a_new_reminder_for_its_new_time()
    {
        var start = new DateTime(2039, 1, 2, 4, 0, 0, DateTimeKind.Utc);
        var (repo, visit) = await Booked(start);
        var inbox = Inbox();
        Assert.Equal(1, (await Service(inbox, start.AddHours(-20)).ProcessAsync(Ct)).Sent);
        await repo.TryTransitionStatusAsync(visit.Id!, AppointmentStatus.Booked, AppointmentStatus.Confirmed, true, start.AddHours(-19));
        var other = new Slot { Id = NewId(), DoctorId = visit.DoctorId, HospitalId = visit.HospitalId, AvailabilityTemplateId = NewId(),
            StartUtc = start.AddHours(1), EndUtc = start.AddHours(1.5), Status = SlotStatus.Open, CreatedAt = Now };
        await mongo.Context.Slots.InsertOneAsync(other, cancellationToken: Ct);

        Assert.Equal(RescheduleWriteResult.Rescheduled, await repo.RescheduleAsync(visit, other, start.AddHours(-18)));
        Assert.Equal(AppointmentStatus.Booked, (await repo.GetByIdAsync(visit.Id!))!.Status);   // confirmed for the old time only
        Assert.Equal(1, (await Service(inbox, start.AddHours(-18)).ProcessAsync(Ct)).Sent);

        var reminders = await new ReminderRepository(mongo.Context).GetForAppointmentsAsync([visit.Id!]);
        Assert.Equal([ReminderStatus.Cancelled, ReminderStatus.Sent], reminders.OrderBy(r => r.StartUtc).Select(r => r.Status));
    }

    [Theory]
    [InlineData(true), InlineData(false)]
    public async Task Automatic_cancellation_loses_to_a_patient_who_confirmed_or_moved_the_visit(bool confirmed)
    {
        var (repo, visit) = await Booked(Now.AddDays(confirmed ? 10 : 11));
        var seenByWorker = await repo.GetByIdAsync(visit.Id!);
        if (confirmed)
            await repo.TryTransitionStatusAsync(visit.Id!, AppointmentStatus.Booked, AppointmentStatus.Confirmed, true, Now);
        else
            await mongo.Context.Appointments.UpdateOneAsync(a => a.Id == visit.Id,
                Builders<Appointment>.Update.Set(a => a.StartUtc, visit.StartUtc.AddHours(5)), cancellationToken: Ct);

        Assert.Equal(CancelWriteResult.AlreadyInactive,
            await repo.CancelAndReleaseSlotAsync(seenByWorker!, "x", SlotRelease.Open, Now, onlyIfUnconfirmed: true));
        Assert.True((await repo.GetByIdAsync(visit.Id!))!.IsActive);
        Assert.Equal(SlotStatus.Booked, (await SlotOf(visit)).Status);
    }

    [Fact]
    public async Task Confirming_and_cancelling_at_the_same_moment_leaves_one_consistent_result()
    {
        for (var i = 0; i < 10; i++)
        {
            var (repo, visit) = await Booked(Now.AddDays(20 + i));
            var confirm = repo.TryTransitionStatusAsync(visit.Id!, AppointmentStatus.Booked, AppointmentStatus.Confirmed, true, Now);
            var cancel = repo.CancelAndReleaseSlotAsync(visit, "x", SlotRelease.Open, Now, onlyIfUnconfirmed: true);
            await Task.WhenAll(confirm, cancel);

            var kept = await confirm;
            Assert.Equal(kept, await cancel != CancelWriteResult.Cancelled);
            Assert.Equal(kept ? AppointmentStatus.Confirmed : AppointmentStatus.Cancelled, (await repo.GetByIdAsync(visit.Id!))!.Status);
            Assert.Equal(kept ? SlotStatus.Booked : SlotStatus.Open, (await SlotOf(visit)).Status);
        }
    }

    [Fact]
    public async Task The_freed_slot_is_held_for_a_waiting_patient()
    {
        var (repo, visit) = await Booked(Now.AddDays(40));
        await new WaitlistRepository(mongo.Context).AddAsync(new WaitlistEntry { Id = NewId(), PatientId = NewId(), DoctorId = visit.DoctorId,
            DoctorName = "Dr", ClinicDate = visit.ClinicDate, JoinedAt = Now });
        Assert.Equal(CancelWriteResult.Cancelled,
            await repo.CancelAndReleaseSlotAsync(visit, "x", SlotRelease.Open, visit.StartUtc.AddHours(-2), onlyIfUnconfirmed: true));
        Assert.Equal(SlotStatus.Held, (await SlotOf(visit)).Status);
    }

    [Fact]
    public async Task Only_an_undecided_leave_case_for_the_same_time_counts()
    {
        var repo = new DoctorLeaveRepository(mongo.Context);
        var (id, start) = (NewId(), Now.AddHours(20));
        await repo.CreateIfAbsentAsync(new DoctorLeaveCase { AppointmentId = id, DoctorId = NewId(), PatientId = NewId(), Reason = "x",
            OriginalStartUtc = start, CreatedAt = Now, DeadlineUtc = Now });
        Assert.True(await repo.HasOpenCaseAsync(id, start));
        Assert.False(await repo.HasOpenCaseAsync(id, start.AddHours(1)));

        var item = await mongo.Context.DoctorLeaveCases.Find(c => c.AppointmentId == id).SingleAsync(Ct);
        await repo.TryEscalateAsync(item.Id!, Now);
        Assert.True(await repo.HasOpenCaseAsync(id, start));
        await repo.ResolveAsync(item.Id!, DoctorLeaveCaseStatus.Dismissed, Now);
        Assert.False(await repo.HasOpenCaseAsync(id, start));
    }
}
