using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

/// <summary>MongoDB persistence for queue tokens and their atomic appointment status changes.</summary>
public sealed class QueueRepository : IQueueRepository
{
    private const int IllegalOperationCode = 20;
    private readonly IMongoClient _client;
    private readonly IMongoCollection<QueueToken> _tokens;
    private readonly IMongoCollection<QueueCounter> _counters;
    private readonly IMongoCollection<Appointment> _appointments;

    public QueueRepository(MongoDbContext context)
    {
        _client = context.Client;
        _tokens = context.QueueTokens;
        _counters = context.QueueCounters;
        _appointments = context.Appointments;
    }

    public async Task<int> NextTokenNumberAsync(string doctorId, string clinicDate)
    {
        var id = $"{doctorId}|{clinicDate}";
        var counter = await _counters.FindOneAndUpdateAsync(
            c => c.Id == id,
            Builders<QueueCounter>.Update.Inc(c => c.Sequence, 1),
            new FindOneAndUpdateOptions<QueueCounter>
            {
                IsUpsert = true,
                ReturnDocument = ReturnDocument.After
            }).ConfigureAwait(false);
        return checked((int)counter.Sequence);
    }

    public async Task<QueueWriteResult> CheckInAsync(QueueToken token, Appointment appointment, DateTime nowUtc)
    {
        try
        {
            using var session = await _client.StartSessionAsync().ConfigureAwait(false);
            return await session.WithTransactionAsync(async (s, ct) =>
            {
                var update = Builders<Appointment>.Update
                    .Set(a => a.Status, AppointmentStatus.CheckedIn)
                    .Set(a => a.UpdatedAt, nowUtc);
                var changed = await _appointments.UpdateOneAsync(s,
                    a => a.Id == appointment.Id && a.IsActive &&
                         (a.Status == AppointmentStatus.Booked || a.Status == AppointmentStatus.Confirmed),
                    update, cancellationToken: ct).ConfigureAwait(false);
                if (changed.ModifiedCount != 1)
                {
                    var alreadyHasToken = await _tokens.Find(s, t => t.AppointmentId == appointment.Id)
                        .AnyAsync(ct).ConfigureAwait(false);
                    if (alreadyHasToken)
                        throw new AlreadyCheckedInException();
                    throw new AppointmentUnavailableException();
                }

                await _tokens.InsertOneAsync(s, token, cancellationToken: ct).ConfigureAwait(false);
                return QueueWriteResult.Success;
            }).ConfigureAwait(false);
        }
        catch (AlreadyCheckedInException)
        {
            return QueueWriteResult.AlreadyCheckedIn;
        }
        catch (AppointmentUnavailableException)
        {
            return QueueWriteResult.NotFound;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return QueueWriteResult.AlreadyCheckedIn;
        }
        catch (MongoCommandException ex) when (ex.Code == IllegalOperationCode)
        {
            return QueueWriteResult.TransactionsUnsupported;
        }
        catch (NotSupportedException)
        {
            return QueueWriteResult.TransactionsUnsupported;
        }
    }

    public Task<List<QueueToken>> GetQueueAsync(string doctorId, string clinicDate) =>
        _tokens.Find(t => t.DoctorId == doctorId && t.ClinicDate == clinicDate)
            .SortByDescending(t => t.IsEmergency).ThenBy(t => t.CheckedInAt).ThenBy(t => t.TokenNumber)
            .ToListAsync();

    public async Task<QueueToken?> GetByIdAsync(string tokenId) =>
        await _tokens.Find(t => t.Id == tokenId).FirstOrDefaultAsync().ConfigureAwait(false);

    public async Task<QueueToken?> GetForPatientTodayAsync(string patientId, string clinicDate) =>
        await _tokens.Find(t => t.PatientId == patientId && t.ClinicDate == clinicDate)
            .SortByDescending(t => t.CheckedInAt).FirstOrDefaultAsync().ConfigureAwait(false);

    public async Task<bool> SetEmergencyAsync(string tokenId, string doctorId, bool isEmergency)
    {
        var result = await _tokens.UpdateOneAsync(
            t => t.Id == tokenId && t.DoctorId == doctorId && t.Status == QueueTokenStatus.Waiting,
            Builders<QueueToken>.Update.Set(t => t.IsEmergency, isEmergency)).ConfigureAwait(false);
        return result.ModifiedCount == 1 || result.MatchedCount == 1;
    }

    public async Task<QueueActionResult> CallNextAsync(string doctorId, string clinicDate, DateTime nowUtc)
    {
        try
        {
            using var session = await _client.StartSessionAsync().ConfigureAwait(false);
            return await session.WithTransactionAsync(async (s, ct) =>
            {
                var next = await _tokens.Find(s, t => t.DoctorId == doctorId &&
                        t.ClinicDate == clinicDate && t.Status == QueueTokenStatus.Waiting)
                    .SortByDescending(t => t.IsEmergency).ThenBy(t => t.CheckedInAt).ThenBy(t => t.TokenNumber)
                    .FirstOrDefaultAsync(ct).ConfigureAwait(false);
                if (next is null)
                    return new QueueActionResult(QueueWriteResult.NotFound);

                var called = await _tokens.UpdateOneAsync(s,
                    t => t.Id == next.Id && t.Status == QueueTokenStatus.Waiting,
                    Builders<QueueToken>.Update.Set(t => t.Status, QueueTokenStatus.Called)
                        .Set(t => t.CalledAt, nowUtc), cancellationToken: ct).ConfigureAwait(false);
                if (called.ModifiedCount != 1)
                    throw new QueueTokenUnavailableException();

                var appointment = await _appointments.UpdateOneAsync(s,
                    a => a.Id == next.AppointmentId && a.IsActive && a.Status == AppointmentStatus.CheckedIn,
                    Builders<Appointment>.Update.Set(a => a.Status, AppointmentStatus.InConsultation)
                        .Set(a => a.UpdatedAt, nowUtc), cancellationToken: ct).ConfigureAwait(false);
                if (appointment.ModifiedCount != 1)
                    throw new QueueTokenUnavailableException();

                next.Status = QueueTokenStatus.Called;
                next.CalledAt = nowUtc;
                return new QueueActionResult(QueueWriteResult.Success, next);
            }).ConfigureAwait(false);
        }
        catch (QueueTokenUnavailableException)
        {
            return new QueueActionResult(QueueWriteResult.NotWaiting);
        }
        catch (MongoCommandException ex) when (ex.Code == IllegalOperationCode)
        {
            return new QueueActionResult(QueueWriteResult.TransactionsUnsupported);
        }
        catch (NotSupportedException)
        {
            return new QueueActionResult(QueueWriteResult.TransactionsUnsupported);
        }
    }

    public async Task<QueueWriteResult> CompleteAsync(string tokenId, string doctorId, DateTime nowUtc)
    {
        try
        {
            using var session = await _client.StartSessionAsync().ConfigureAwait(false);
            return await session.WithTransactionAsync(async (s, ct) =>
            {
                var token = await _tokens.Find(s, t => t.Id == tokenId && t.DoctorId == doctorId &&
                        t.Status == QueueTokenStatus.Called).FirstOrDefaultAsync(ct).ConfigureAwait(false);
                if (token is null)
                    return QueueWriteResult.NotWaiting;

                var tokenUpdate = await _tokens.UpdateOneAsync(s,
                    t => t.Id == tokenId && t.Status == QueueTokenStatus.Called,
                    Builders<QueueToken>.Update.Set(t => t.Status, QueueTokenStatus.Done)
                        .Set(t => t.CompletedAt, nowUtc), cancellationToken: ct).ConfigureAwait(false);
                if (tokenUpdate.ModifiedCount != 1)
                    return QueueWriteResult.NotWaiting;

                var appointmentUpdate = await _appointments.UpdateOneAsync(s,
                    a => a.Id == token.AppointmentId && a.IsActive && a.Status == AppointmentStatus.InConsultation,
                    Builders<Appointment>.Update.Set(a => a.Status, AppointmentStatus.Completed)
                        .Set(a => a.IsActive, false).Set(a => a.UpdatedAt, nowUtc),
                    cancellationToken: ct).ConfigureAwait(false);
                if (appointmentUpdate.ModifiedCount != 1)
                    throw new QueueTokenUnavailableException();

                return QueueWriteResult.Success;
            }).ConfigureAwait(false);
        }
        catch (QueueTokenUnavailableException)
        {
            return QueueWriteResult.NotWaiting;
        }
        catch (MongoCommandException ex) when (ex.Code == IllegalOperationCode)
        {
            return QueueWriteResult.TransactionsUnsupported;
        }
        catch (NotSupportedException)
        {
            return QueueWriteResult.TransactionsUnsupported;
        }
    }

    private sealed class AppointmentUnavailableException : Exception;
    private sealed class AlreadyCheckedInException : Exception;
    private sealed class QueueTokenUnavailableException : Exception;
}
