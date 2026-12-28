using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

/// <summary>F17 – all MongoDB queries for prescriptions.</summary>
public class PrescriptionRepository : IPrescriptionRepository
{
    private const int IllegalOperationCode = 20;
    private readonly IMongoClient _client;
    private readonly IMongoCollection<Prescription> _prescriptions;

    public PrescriptionRepository(MongoDbContext context)
    {
        _client = context.Client;
        _prescriptions = context.Prescriptions;
    }

    public async Task<Prescription?> GetByIdAsync(string id) =>
        await _prescriptions.Find(p => p.Id == id).FirstOrDefaultAsync();

    public async Task<Prescription?> GetLatestByEncounterAsync(string encounterId) =>
        await _prescriptions.Find(p => p.EncounterId == encounterId && p.IsLatest).FirstOrDefaultAsync();

    public async Task<Prescription?> GetByCodeAsync(string verificationCode) =>
        await _prescriptions.Find(p => p.VerificationCode == verificationCode).FirstOrDefaultAsync();

    public Task<List<Prescription>> GetVersionsAsync(string encounterId) =>
        _prescriptions.Find(p => p.EncounterId == encounterId).SortByDescending(p => p.Version).ToListAsync();

    public Task<List<Prescription>> GetLatestByPatientAsync(string patientId) =>
        _prescriptions.Find(p => p.PatientId == patientId && p.IsLatest).SortByDescending(p => p.CreatedAt).ToListAsync();

    public async Task<PrescriptionWriteResult> CreateAsync(Prescription prescription)
    {
        try
        {
            await _prescriptions.InsertOneAsync(prescription);
            return PrescriptionWriteResult.Saved;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return DuplicateReason(ex);
        }
    }

    public async Task<PrescriptionWriteResult> AddVersionAsync(string previousId, Prescription next)
    {
        try
        {
            using var session = await _client.StartSessionAsync();
            return await session.WithTransactionAsync(async (s, ct) =>
            {
                var retired = await _prescriptions.UpdateOneAsync(s,
                    p => p.Id == previousId && p.IsLatest && p.DispensedTotal == 0,
                    Builders<Prescription>.Update.Set(p => p.IsLatest, false), cancellationToken: ct);
                if (retired.ModifiedCount != 1) throw new PreviousVersionChangedException();

                await _prescriptions.InsertOneAsync(s, next, cancellationToken: ct);
                return PrescriptionWriteResult.Saved;
            });
        }
        catch (PreviousVersionChangedException) { return PrescriptionWriteResult.Conflict; }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey) { return DuplicateReason(ex); }
        catch (MongoCommandException ex) when (ex.Code == IllegalOperationCode) { return PrescriptionWriteResult.TransactionsUnsupported; }
        catch (NotSupportedException) { return PrescriptionWriteResult.TransactionsUnsupported; }
    }

    private static PrescriptionWriteResult DuplicateReason(MongoWriteException ex) =>
        ex.WriteError.Message.Contains(PrescriptionIndexes.VerificationCode, StringComparison.Ordinal)
            ? PrescriptionWriteResult.CodeTaken
            : PrescriptionWriteResult.Conflict;

    /// <summary>Thrown inside the transaction to abort it.</summary>
    private sealed class PreviousVersionChangedException : Exception;
}
