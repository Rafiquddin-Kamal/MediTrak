using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

/// <summary>
/// F2 – MongoDB queries for appointments, including the booking transaction that spans the
/// slots and appointments collections. Services never see the driver or the session.
/// </summary>
public sealed class AppointmentRepository : IAppointmentRepository
{
    /// <summary>MongoDB's IllegalOperation code, returned when a transaction is started on a standalone server.</summary>
    private const int IllegalOperationCode = 20;

    private readonly IMongoClient _client;
    private readonly IMongoCollection<Appointment> _appointments;
    private readonly IMongoCollection<Slot> _slots;
    private readonly IMongoCollection<PatientProfile> _patientProfiles;
    private readonly IMongoCollection<WaitlistEntry> _waitlist;

    public AppointmentRepository(MongoDbContext context)
    {
        _client = context.Client;
        _appointments = context.Appointments;
        _slots = context.Slots;
        _patientProfiles = context.PatientProfiles;
        _waitlist = context.WaitlistEntries;
    }

    public async Task<Appointment?> GetByIdAsync(string id) =>
        await _appointments.Find(a => a.Id == id).FirstOrDefaultAsync().ConfigureAwait(false);

    public async Task<bool> TryTransitionStatusAsync(string appointmentId, AppointmentStatus expectedStatus,
        AppointmentStatus newStatus, bool isActive, DateTime nowUtc)
    {
        var update = Builders<Appointment>.Update.Set(a => a.Status, newStatus)
            .Set(a => a.IsActive, isActive).Set(a => a.UpdatedAt, nowUtc);
        var result = await _appointments.UpdateOneAsync(
            a => a.Id == appointmentId && a.IsActive && a.Status == expectedStatus, update).ConfigureAwait(false);
        return result.ModifiedCount == 1;
    }

    public async Task<List<Appointment>> MarkOverdueNoShowsAsync(DateTime cutoffUtc, DateTime nowUtc)
    {
        // Only appointments that were never checked in can become NoShow. The conditional update
        // makes concurrent workers safe and releases the active-booking uniqueness constraints.
        var filter = Builders<Appointment>.Filter.Eq(a => a.IsActive, true) &
            Builders<Appointment>.Filter.Lte(a => a.StartUtc, cutoffUtc) &
            Builders<Appointment>.Filter.In(a => a.Status, new[] { AppointmentStatus.Booked, AppointmentStatus.Confirmed });
        var candidates = await _appointments.Find(filter).ToListAsync().ConfigureAwait(false);
        var changed = new List<Appointment>();
        foreach (var appointment in candidates)
        {
            var update = Builders<Appointment>.Update.Set(a => a.Status, AppointmentStatus.NoShow)
                .Set(a => a.IsActive, false).Set(a => a.UpdatedAt, nowUtc);
            var result = await _appointments.UpdateOneAsync(
                a => a.Id == appointment.Id && a.IsActive &&
                     (a.Status == AppointmentStatus.Booked || a.Status == AppointmentStatus.Confirmed) && a.StartUtc <= cutoffUtc,
                update).ConfigureAwait(false);
            if (result.ModifiedCount == 1)
            {
                appointment.Status = AppointmentStatus.NoShow;
                appointment.IsActive = false;
                appointment.UpdatedAt = nowUtc;
                changed.Add(appointment);
            }
        }
        return changed;
    }


    public Task<List<Appointment>> GetByIdsAsync(IEnumerable<string> ids)
    {
        var wanted = ids.Distinct().ToList();
        return wanted.Count == 0
            ? Task.FromResult(new List<Appointment>())
            : _appointments.Find(Builders<Appointment>.Filter.In(a => a.Id, wanted)).ToListAsync();
    }

    public Task<List<Appointment>> GetUnconfirmedStartingAsync(DateTime afterUtc, DateTime untilUtc) =>
        _appointments.Find(a => a.Status == AppointmentStatus.Booked && a.IsActive && a.StartUtc > afterUtc && a.StartUtc <= untilUtc)
            .SortBy(a => a.StartUtc).ToListAsync();

    public Task<List<Appointment>> GetForPatientAsync(string patientId) =>
        _appointments.Find(a => a.PatientId == patientId).SortBy(a => a.StartUtc).ToListAsync();

    public Task<List<Appointment>> GetForDoctorAsync(string doctorId, DateTime fromUtc, DateTime toUtc) =>
        _appointments.Find(a => a.DoctorId == doctorId && a.StartUtc >= fromUtc && a.StartUtc < toUtc)
            .SortBy(a => a.StartUtc).ToListAsync();

    public Task<List<Appointment>> GetActiveForDoctorAsync(string doctorId, DateTime fromUtc, DateTime toUtc) =>
        _appointments.Find(a => a.DoctorId == doctorId && a.IsActive && a.StartUtc > fromUtc && a.StartUtc < toUtc)
            .SortBy(a => a.StartUtc).ToListAsync();

    public Task<List<Appointment>> GetActiveOverlappingForDoctorAsync(string doctorId, DateTime fromUtc, DateTime toUtc, DateTime nowUtc) =>
        _appointments.Find(a => a.DoctorId == doctorId && a.IsActive && a.StartUtc > nowUtc && a.StartUtc < toUtc && a.EndUtc > fromUtc &&
            (a.Status == AppointmentStatus.Booked || a.Status == AppointmentStatus.Confirmed))
            .SortBy(a => a.StartUtc).ToListAsync();

    public async Task<List<Appointment>> FlagUpcomingForDoctorAsync(string doctorId, DateTime fromUtc, string reason, DateTime nowUtc)
    {
        var filter = Builders<Appointment>.Filter.Eq(a => a.DoctorId, doctorId) &
            Builders<Appointment>.Filter.Eq(a => a.IsActive, true) &
            Builders<Appointment>.Filter.Gt(a => a.StartUtc, fromUtc) &
            Builders<Appointment>.Filter.In(a => a.Status, new[] { AppointmentStatus.Booked, AppointmentStatus.Confirmed });
        var candidates = await _appointments.Find(filter).SortBy(a => a.StartUtc).ToListAsync().ConfigureAwait(false);
        var flagged = new List<Appointment>();
        foreach (var appointment in candidates)
        {
            var update = Builders<Appointment>.Update
                .Set(a => a.DoctorVerificationIssue, reason)
                .Set(a => a.DoctorVerificationFlaggedAt, nowUtc)
                .Set(a => a.UpdatedAt, nowUtc);
            var changed = await _appointments.UpdateOneAsync(a => a.Id == appointment.Id && a.IsActive &&
                a.DoctorId == doctorId && a.StartUtc > fromUtc &&
                (a.Status == AppointmentStatus.Booked || a.Status == AppointmentStatus.Confirmed) &&
                a.DoctorVerificationIssue == null, update).ConfigureAwait(false);
            if (changed.ModifiedCount == 1)
            {
                appointment.DoctorVerificationIssue = reason;
                appointment.DoctorVerificationFlaggedAt = nowUtc;
                appointment.UpdatedAt = nowUtc;
                flagged.Add(appointment);
            }
        }
        return flagged;
    }

    public Task<bool> HasWithDoctorAsync(string patientId, string doctorId) =>
        _appointments.Find(a => a.PatientId == patientId && a.DoctorId == doctorId &&
            a.Status != AppointmentStatus.Cancelled && a.Status != AppointmentStatus.NoShow).AnyAsync();

    public Task<List<Appointment>> GetActiveBySlotIdsAsync(IEnumerable<string> slotIds)
    {
        var ids = slotIds.Distinct().ToList();
        return ids.Count == 0
            ? Task.FromResult(new List<Appointment>())
            : _appointments.Find(Builders<Appointment>.Filter.In(a => a.SlotId, ids) & Builders<Appointment>.Filter.Eq(a => a.IsActive, true)).ToListAsync();
    }

    public async Task<CancelWriteResult> CancelAndReleaseSlotAsync(Appointment appointment, string reason, SlotRelease release, DateTime nowUtc, bool enforcePatientChangeCutoff = false, bool recordLateCancellationStrike = false, bool onlyIfUnconfirmed = false)
    {
        try
        {
            using var session = await _client.StartSessionAsync().ConfigureAwait(false);
            return await session.WithTransactionAsync(async (s, ct) =>
            {
                var cancel = Builders<Appointment>.Update
                    .Set(a => a.Status, AppointmentStatus.Cancelled)
                    .Set(a => a.IsActive, false)
                    .Set(a => a.CancelledAt, nowUtc)
                    .Set(a => a.CancellationReason, reason)
                    .Set(a => a.UpdatedAt, nowUtc);
                var appointmentFilter = Builders<Appointment>.Filter.Eq(a => a.Id, appointment.Id) &
                    Builders<Appointment>.Filter.Eq(a => a.IsActive, true);
                if (enforcePatientChangeCutoff)
                    appointmentFilter &= Builders<Appointment>.Filter.Eq(a => a.SlotId, appointment.SlotId) &
                        Builders<Appointment>.Filter.In(a => a.Status, new[] { AppointmentStatus.Booked, AppointmentStatus.Confirmed }) &
                        Builders<Appointment>.Filter.Gt(a => a.StartUtc, nowUtc.AddHours(2));
                if (onlyIfUnconfirmed)
                    appointmentFilter &= Builders<Appointment>.Filter.Eq(a => a.SlotId, appointment.SlotId) &
                        Builders<Appointment>.Filter.Eq(a => a.StartUtc, appointment.StartUtc) &
                        Builders<Appointment>.Filter.Eq(a => a.Status, AppointmentStatus.Booked);
                var cancelled = await _appointments.UpdateOneAsync(s, appointmentFilter, cancel, cancellationToken: ct)
                    .ConfigureAwait(false);
                if (cancelled.ModifiedCount != 1)
                    return CancelWriteResult.AlreadyInactive;

                if (release == SlotRelease.Delete)
                {
                    var deleted = await _slots.DeleteOneAsync(s, x => x.Id == appointment.SlotId, cancellationToken: ct).ConfigureAwait(false);
                    if (deleted.DeletedCount != 1) throw new SlotReleaseFailedException();
                }
                else
                {
                    var (nextStatus, heldUntil) = release == SlotRelease.Open
                        ? await StatusAfterReleaseAsync(s, appointment.DoctorId, appointment.ClinicDate, appointment.StartUtc, nowUtc, ct).ConfigureAwait(false)
                        : (SlotStatus.Blocked, (DateTime?)null);
                    var released = await _slots.UpdateOneAsync(s,
                        x => x.Id == appointment.SlotId && x.Status == SlotStatus.Booked && x.AppointmentId == appointment.Id,
                        Builders<Slot>.Update.Set(x => x.Status, nextStatus).Set(x => x.AppointmentId, null).Set(x => x.HeldUntil, heldUntil),
                        cancellationToken: ct).ConfigureAwait(false);
                    if (released.ModifiedCount != 1) throw new SlotReleaseFailedException();
                }
                if (recordLateCancellationStrike)
                    await _patientProfiles.UpdateOneAsync(s, p => p.Id == appointment.PatientId,
                        BookingPolicyStrikeUpdate.Create(nowUtc), new UpdateOptions { IsUpsert = true }, cancellationToken: ct).ConfigureAwait(false);
                return CancelWriteResult.Cancelled;
            }).ConfigureAwait(false);
        }
        catch (SlotReleaseFailedException)
        {
            return CancelWriteResult.AlreadyInactive;
        }
        catch (MongoCommandException ex) when (ex.Code == IllegalOperationCode)
        {
            return CancelWriteResult.TransactionsUnsupported;
        }
        catch (NotSupportedException)
        {
            return CancelWriteResult.TransactionsUnsupported;
        }
    }

    public async Task<RescheduleWriteResult> RescheduleAsync(Appointment appointment, Slot replacement, DateTime nowUtc, bool blockOriginalSlot = false)
    {
        if (string.IsNullOrWhiteSpace(appointment.Id)) throw new ArgumentException("An appointment ID is required.", nameof(appointment));
        if (replacement.Id == appointment.SlotId) return RescheduleWriteResult.SlotTaken;
        try
        {
            using var session = await _client.StartSessionAsync().ConfigureAwait(false);
            return await session.WithTransactionAsync(async (s, ct) =>
            {
                // The caller's object already carries the replacement's details; the stored one still describes the old slot.
                var original = await _appointments.Find(s, a => a.Id == appointment.Id).FirstOrDefaultAsync(ct).ConfigureAwait(false);
                if (original is null) return RescheduleWriteResult.AlreadyInactive;

                var update = Builders<Appointment>.Update
                    .Set(a => a.SlotId, replacement.Id!)
                    .Set(a => a.DoctorId, replacement.DoctorId)
                    .Set(a => a.HospitalId, replacement.HospitalId)
                    .Set(a => a.StartUtc, replacement.StartUtc)
                    .Set(a => a.EndUtc, replacement.EndUtc)
                    .Set(a => a.ClinicDate, appointment.ClinicDate)
                    .Set(a => a.DoctorName, appointment.DoctorName)
                    .Set(a => a.HospitalName, appointment.HospitalName)
                    .Set(a => a.Status, appointment.Status)
                    .Set(a => a.UpdatedAt, nowUtc)
                    .Inc(a => a.RescheduleCount, 1);
                var changed = await _appointments.UpdateOneAsync(s,
                    a => a.Id == appointment.Id && a.SlotId == appointment.SlotId && a.IsActive && a.RescheduleCount < 2 &&
                         (a.Status == AppointmentStatus.Booked || a.Status == AppointmentStatus.Confirmed) &&
                         (blockOriginalSlot || a.StartUtc > nowUtc.AddHours(2)),
                    update, cancellationToken: ct).ConfigureAwait(false);
                if (changed.ModifiedCount != 1)
                {
                    var current = await _appointments.Find(s, a => a.Id == appointment.Id).FirstOrDefaultAsync(ct).ConfigureAwait(false);
                    return current is { IsActive: true, RescheduleCount: >= 2 }
                        ? RescheduleWriteResult.RescheduleLimitReached : RescheduleWriteResult.AlreadyInactive;
                }

                var reserved = await _slots.UpdateOneAsync(s,
                    x => x.Id == replacement.Id && x.Status == SlotStatus.Open && x.StartUtc > nowUtc,
                    Builders<Slot>.Update.Set(x => x.Status, SlotStatus.Booked).Set(x => x.AppointmentId, appointment.Id).Set(x => x.HeldUntil, null),
                    cancellationToken: ct).ConfigureAwait(false);
                if (reserved.ModifiedCount != 1) throw new SlotTakenException();

                var (nextStatus, heldUntil) = blockOriginalSlot
                    ? (SlotStatus.Blocked, (DateTime?)null)
                    : await StatusAfterReleaseAsync(s, original.DoctorId, original.ClinicDate, original.StartUtc, nowUtc, ct).ConfigureAwait(false);
                var released = await _slots.UpdateOneAsync(s,
                    x => x.Id == appointment.SlotId && x.Status == SlotStatus.Booked && x.AppointmentId == appointment.Id,
                    Builders<Slot>.Update.Set(x => x.Status, nextStatus).Set(x => x.AppointmentId, null).Set(x => x.HeldUntil, heldUntil),
                    cancellationToken: ct).ConfigureAwait(false);
                if (released.ModifiedCount != 1) throw new SlotReleaseFailedException();
                return RescheduleWriteResult.Rescheduled;
            }).ConfigureAwait(false);
        }
        catch (SlotTakenException) { return RescheduleWriteResult.SlotTaken; }
        catch (SlotReleaseFailedException) { return RescheduleWriteResult.AlreadyInactive; }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        { return RescheduleWriteResult.DuplicateDay; }
        catch (MongoCommandException ex) when (ex.Code == IllegalOperationCode) { return RescheduleWriteResult.TransactionsUnsupported; }
        catch (NotSupportedException) { return RescheduleWriteResult.TransactionsUnsupported; }
    }

    /// <summary>
    /// F5: a freed slot goes straight to Held when someone is waiting for that doctor and day, so nobody can book it
    /// before it is offered. HeldUntil = now means "not offered yet": WaitlistService offers it right after the commit,
    /// or its worker does if the app stops in between.
    /// </summary>
    private async Task<(SlotStatus Status, DateTime? HeldUntil)> StatusAfterReleaseAsync(IClientSessionHandle session,
        string doctorId, string clinicDate, DateTime startUtc, DateTime nowUtc, CancellationToken ct)
    {
        var hold = WaitlistEntry.CanBeOffered(startUtc, nowUtc) &&
            await _waitlist.Find(session, e => e.DoctorId == doctorId && e.ClinicDate == clinicDate && e.Status == WaitlistStatus.Waiting)
                .AnyAsync(ct).ConfigureAwait(false);
        return hold ? (SlotStatus.Held, nowUtc) : (SlotStatus.Open, null);
    }

    public Task<bool> HasActiveOnDayAsync(string patientId, string doctorId, string clinicDate) =>
        _appointments.Find(a => a.PatientId == patientId && a.DoctorId == doctorId &&
                                a.ClinicDate == clinicDate && a.IsActive).AnyAsync();

    public Task<bool> HasActiveOverlapAsync(string patientId, DateTime startUtc, DateTime endUtc) =>
        _appointments.Find(a => a.PatientId == patientId && a.IsActive &&
                                a.StartUtc < endUtc && a.EndUtc > startUtc).AnyAsync();

    public async Task<BookingWriteResult> BookAsync(Appointment appointment, DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(appointment.Id))
            throw new ArgumentException("Generate the appointment id before booking, so the slot can point to it.", nameof(appointment));

        try
        {
            using var session = await _client.StartSessionAsync().ConfigureAwait(false);

            // WithTransactionAsync commits at the end, aborts if the callback throws, and retries the whole
            // callback on transient errors such as a write conflict with a simultaneous booking of the same slot.
            // On the retry the slot is already Booked, so the conditional update below matches nothing.
            return await session.WithTransactionAsync(async (s, ct) =>
            {
                var slotFilter = Builders<Slot>.Filter.Eq(x => x.Id, appointment.SlotId) &
                                 Builders<Slot>.Filter.Eq(x => x.Status, SlotStatus.Open) &
                                 Builders<Slot>.Filter.Gt(x => x.StartUtc, nowUtc);
                var reserve = Builders<Slot>.Update
                    .Set(x => x.Status, SlotStatus.Booked)
                    .Set(x => x.AppointmentId, appointment.Id);

                var reserved = await _slots.UpdateOneAsync(s, slotFilter, reserve, cancellationToken: ct).ConfigureAwait(false);
                if (reserved.ModifiedCount != 1)
                    throw new SlotTakenException();

                await _appointments.InsertOneAsync(s, appointment, cancellationToken: ct).ConfigureAwait(false);
                return BookingWriteResult.Booked;
            }).ConfigureAwait(false);
        }
        catch (SlotTakenException)
        {
            return BookingWriteResult.SlotTaken;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return ex.WriteError.Message.Contains(AppointmentIndexes.PatientDoctorDay, StringComparison.Ordinal)
                ? BookingWriteResult.DuplicateDay
                : BookingWriteResult.SlotTaken;
        }
        catch (MongoCommandException ex) when (ex.Code == IllegalOperationCode)
        {
            return BookingWriteResult.TransactionsUnsupported;
        }
        catch (NotSupportedException)
        {
            // Raised by the driver itself when it already knows the server is standalone.
            return BookingWriteResult.TransactionsUnsupported;
        }
    }

    /// <summary>Thrown inside the transaction to abort it when the slot is no longer Open.</summary>
    private sealed class SlotTakenException : Exception;
    private sealed class SlotReleaseFailedException : Exception;
}
