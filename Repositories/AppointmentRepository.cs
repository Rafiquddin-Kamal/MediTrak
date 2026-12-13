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

    public AppointmentRepository(MongoDbContext context)
    {
        _client = context.Client;
        _appointments = context.Appointments;
        _slots = context.Slots;
    }

    public async Task<Appointment?> GetByIdAsync(string id) =>
        await _appointments.Find(a => a.Id == id).FirstOrDefaultAsync().ConfigureAwait(false);

    public Task<List<Appointment>> GetForPatientAsync(string patientId) =>
        _appointments.Find(a => a.PatientId == patientId).SortBy(a => a.StartUtc).ToListAsync();

    public Task<List<Appointment>> GetForDoctorAsync(string doctorId, DateTime fromUtc, DateTime toUtc) =>
        _appointments.Find(a => a.DoctorId == doctorId && a.StartUtc >= fromUtc && a.StartUtc < toUtc)
            .SortBy(a => a.StartUtc).ToListAsync();

    public Task<List<Appointment>> GetActiveForDoctorAsync(string doctorId, DateTime fromUtc, DateTime toUtc) =>
        _appointments.Find(a => a.DoctorId == doctorId && a.IsActive && a.StartUtc > fromUtc && a.StartUtc < toUtc)
            .SortBy(a => a.StartUtc).ToListAsync();

    public Task<List<Appointment>> GetActiveBySlotIdsAsync(IEnumerable<string> slotIds)
    {
        var ids = slotIds.Distinct().ToList();
        return ids.Count == 0
            ? Task.FromResult(new List<Appointment>())
            : _appointments.Find(Builders<Appointment>.Filter.In(a => a.SlotId, ids) & Builders<Appointment>.Filter.Eq(a => a.IsActive, true)).ToListAsync();
    }

    public async Task<CancelWriteResult> CancelAndReleaseSlotAsync(Appointment appointment, string reason, SlotRelease release, DateTime nowUtc)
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
                var cancelled = await _appointments.UpdateOneAsync(s, a => a.Id == appointment.Id && a.IsActive, cancel, cancellationToken: ct)
                    .ConfigureAwait(false);
                if (cancelled.ModifiedCount != 1)
                    return CancelWriteResult.AlreadyInactive;

                if (release == SlotRelease.Delete)
                    await _slots.DeleteOneAsync(s, x => x.Id == appointment.SlotId, cancellationToken: ct).ConfigureAwait(false);
                else
                    await _slots.UpdateOneAsync(s, x => x.Id == appointment.SlotId,
                        Builders<Slot>.Update.Set(x => x.Status, SlotStatus.Blocked).Set(x => x.AppointmentId, null).Set(x => x.HeldUntil, null),
                        cancellationToken: ct).ConfigureAwait(false);
                return CancelWriteResult.Cancelled;
            }).ConfigureAwait(false);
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
}
