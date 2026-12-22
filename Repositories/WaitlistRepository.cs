using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

public sealed class WaitlistRepository : IWaitlistRepository
{
    /// <summary>MongoDB's IllegalOperation code, returned when a transaction is started on a standalone server.</summary>
    private const int IllegalOperationCode = 20;

    private readonly IMongoClient _client;
    private readonly IMongoCollection<WaitlistEntry> _entries;
    private readonly IMongoCollection<Slot> _slots;
    private readonly IMongoCollection<Appointment> _appointments;

    public WaitlistRepository(MongoDbContext context)
    {
        _client = context.Client;
        _entries = context.WaitlistEntries;
        _slots = context.Slots;
        _appointments = context.Appointments;
    }

    public async Task<bool> AddAsync(WaitlistEntry entry)
    {
        try
        {
            await _entries.InsertOneAsync(entry).ConfigureAwait(false);
            return true;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    public async Task<WaitlistEntry?> GetByIdAsync(string id) =>
        await _entries.Find(e => e.Id == id).FirstOrDefaultAsync().ConfigureAwait(false);

    public Task<List<WaitlistEntry>> GetForPatientAsync(string patientId, int limit) =>
        _entries.Find(e => e.PatientId == patientId).SortByDescending(e => e.JoinedAt).Limit(limit).ToListAsync();

    public Task<List<WaitlistEntry>> GetWaitingAsync(string doctorId, string clinicDate) =>
        _entries.Find(e => e.DoctorId == doctorId && e.ClinicDate == clinicDate && e.Status == WaitlistStatus.Waiting)
            .SortBy(e => e.JoinedAt).ThenBy(e => e.Id).ToListAsync();

    public Task<List<WaitlistEntry>> GetActiveForDayAsync(string doctorId, string clinicDate) =>
        _entries.Find(e => e.DoctorId == doctorId && e.ClinicDate == clinicDate && e.IsActive).ToListAsync();

    public async Task<WaitlistEntry?> GetOfferForSlotAsync(string slotId) =>
        await _entries.Find(e => e.OfferedSlotId == slotId && e.Status == WaitlistStatus.Offered)
            .FirstOrDefaultAsync().ConfigureAwait(false);

    public Task<List<WaitlistEntry>> GetOfferedAsync(string? doctorId) =>
        doctorId is null
            ? _entries.Find(e => e.Status == WaitlistStatus.Offered).ToListAsync()
            : _entries.Find(e => e.DoctorId == doctorId && e.Status == WaitlistStatus.Offered).ToListAsync();

    public async Task<WaitlistOfferResult> OfferAsync(string entryId, Slot slot, string hospitalName, DateTime expiresAt, DateTime nowUtc)
    {
        try
        {
            using var session = await _client.StartSessionAsync().ConfigureAwait(false);
            return await session.WithTransactionAsync(async (s, ct) =>
            {
                // The expected HeldUntil makes this compare-and-swap: only one worker can make each offer.
                var held = await _slots.UpdateOneAsync(s,
                    x => x.Id == slot.Id && x.Status == SlotStatus.Held && x.HeldUntil == slot.HeldUntil,
                    Builders<Slot>.Update.Set(x => x.HeldUntil, expiresAt), cancellationToken: ct).ConfigureAwait(false);
                if (held.MatchedCount != 1) throw new OfferFailedException(WaitlistOfferResult.SlotUnavailable);

                var offered = await _entries.UpdateOneAsync(s,
                    e => e.Id == entryId && e.Status == WaitlistStatus.Waiting,
                    Builders<WaitlistEntry>.Update.Set(e => e.Status, WaitlistStatus.Offered)
                        .Set(e => e.OfferedSlotId, slot.Id).Set(e => e.OfferStartUtc, slot.StartUtc)
                        .Set(e => e.OfferHospitalName, hospitalName).Set(e => e.OfferExpiresAt, expiresAt)
                        .Set(e => e.UpdatedAt, nowUtc),
                    cancellationToken: ct).ConfigureAwait(false);
                if (offered.ModifiedCount != 1) throw new OfferFailedException(WaitlistOfferResult.EntryUnavailable);
                return WaitlistOfferResult.Offered;
            }).ConfigureAwait(false);
        }
        catch (OfferFailedException ex) { return ex.Result; }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        { return WaitlistOfferResult.SlotUnavailable; }
        catch (MongoCommandException ex) when (ex.Code == IllegalOperationCode) { return WaitlistOfferResult.TransactionsUnsupported; }
        catch (NotSupportedException) { return WaitlistOfferResult.TransactionsUnsupported; }
    }

    public async Task<BookingWriteResult> AcceptAsync(string entryId, Appointment appointment, DateTime nowUtc)
    {
        try
        {
            using var session = await _client.StartSessionAsync().ConfigureAwait(false);
            return await session.WithTransactionAsync(async (s, ct) =>
            {
                var accepted = await _entries.UpdateOneAsync(s,
                    e => e.Id == entryId && e.PatientId == appointment.PatientId && e.Status == WaitlistStatus.Offered &&
                         e.OfferedSlotId == appointment.SlotId && e.OfferExpiresAt > nowUtc,
                    Builders<WaitlistEntry>.Update.Set(e => e.Status, WaitlistStatus.Accepted).Set(e => e.IsActive, false)
                        .Set(e => e.AppointmentId, appointment.Id).Set(e => e.UpdatedAt, nowUtc),
                    cancellationToken: ct).ConfigureAwait(false);
                if (accepted.ModifiedCount != 1) throw new OfferGoneException();

                var booked = await _slots.UpdateOneAsync(s,
                    x => x.Id == appointment.SlotId && x.Status == SlotStatus.Held && x.HeldUntil > nowUtc && x.StartUtc > nowUtc,
                    Builders<Slot>.Update.Set(x => x.Status, SlotStatus.Booked).Set(x => x.HeldUntil, null)
                        .Set(x => x.AppointmentId, appointment.Id),
                    cancellationToken: ct).ConfigureAwait(false);
                if (booked.ModifiedCount != 1) throw new OfferGoneException();

                await _appointments.InsertOneAsync(s, appointment, cancellationToken: ct).ConfigureAwait(false);
                return BookingWriteResult.Booked;
            }).ConfigureAwait(false);
        }
        catch (OfferGoneException) { return BookingWriteResult.SlotTaken; }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return ex.WriteError.Message.Contains(AppointmentIndexes.PatientDoctorDay, StringComparison.Ordinal)
                ? BookingWriteResult.DuplicateDay
                : BookingWriteResult.SlotTaken;
        }
        catch (MongoCommandException ex) when (ex.Code == IllegalOperationCode) { return BookingWriteResult.TransactionsUnsupported; }
        catch (NotSupportedException) { return BookingWriteResult.TransactionsUnsupported; }
    }

    public async Task<bool> TryEndAsync(WaitlistEntry entry, WaitlistStatus newStatus, DateTime nowUtc)
    {
        var result = await _entries.UpdateOneAsync(
            e => e.Id == entry.Id && e.Status == entry.Status && e.OfferedSlotId == entry.OfferedSlotId,
            Builders<WaitlistEntry>.Update.Set(e => e.Status, newStatus).Set(e => e.IsActive, false)
                .Set(e => e.UpdatedAt, nowUtc)).ConfigureAwait(false);
        return result.ModifiedCount == 1;
    }

    public async Task<bool> ReturnToWaitingAsync(WaitlistEntry entry, DateTime nowUtc)
    {
        var result = await _entries.UpdateOneAsync(
            e => e.Id == entry.Id && e.Status == WaitlistStatus.Offered && e.OfferedSlotId == entry.OfferedSlotId,
            Builders<WaitlistEntry>.Update.Set(e => e.Status, WaitlistStatus.Waiting)
                .Set(e => e.OfferedSlotId, null).Set(e => e.OfferStartUtc, null).Set(e => e.OfferHospitalName, null)
                .Set(e => e.OfferExpiresAt, null).Set(e => e.UpdatedAt, nowUtc)).ConfigureAwait(false);
        return result.ModifiedCount == 1;
    }

    public async Task<long> CloseWaitingBeforeAsync(string clinicDate, DateTime nowUtc)
    {
        // "yyyy-MM-dd" sorts by date, so a string comparison is enough.
        var filter = Builders<WaitlistEntry>.Filter.Eq(e => e.Status, WaitlistStatus.Waiting) &
                     Builders<WaitlistEntry>.Filter.Lt(e => e.ClinicDate, clinicDate);
        var result = await _entries.UpdateManyAsync(filter,
            Builders<WaitlistEntry>.Update.Set(e => e.Status, WaitlistStatus.Closed).Set(e => e.IsActive, false)
                .Set(e => e.UpdatedAt, nowUtc)).ConfigureAwait(false);
        return result.ModifiedCount;
    }

    private sealed class OfferGoneException : Exception;
    private sealed class OfferFailedException(WaitlistOfferResult result) : Exception
    {
        public WaitlistOfferResult Result { get; } = result;
    }
}
