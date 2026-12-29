using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

public sealed class RecordAccessRepository : IRecordAccessRepository
{
    private readonly IMongoCollection<AccessConsent> _consents;
    private readonly IMongoCollection<AccessLog> _log;

    public RecordAccessRepository(MongoDbContext context)
    {
        _consents = context.AccessConsents;
        _log = context.AccessLogs;
    }

    public async Task<AccessConsent?> GetConsentAsync(string patientId, string doctorId) =>
        await _consents.Find(c => c.PatientId == patientId && c.DoctorId == doctorId).FirstOrDefaultAsync();

    public Task<List<AccessConsent>> GetConsentsAsync(string patientId) =>
        _consents.Find(c => c.PatientId == patientId).ToListAsync();

    public Task SetConsentAsync(string patientId, string doctorId, string doctorName, ConsentStatus status, DateTime nowUtc) =>
        _consents.UpdateOneAsync(
            c => c.PatientId == patientId && c.DoctorId == doctorId,
            Builders<AccessConsent>.Update
                .Set(c => c.DoctorName, doctorName)
                .Set(c => c.Status, status)
                .Set(c => c.DecidedAt, nowUtc),
            new UpdateOptions { IsUpsert = true });

    public Task AddLogAsync(AccessLog entry) => _log.InsertOneAsync(entry);

    public async Task<AccessLog?> GetLatestEmergencyAsync(string patientId, string doctorId, DateTime afterUtc) =>
        await _log.Find(l => l.PatientId == patientId && l.ActorId == doctorId && l.Area == RecordArea.EmergencyRequest && l.At > afterUtc)
            .SortByDescending(l => l.At).FirstOrDefaultAsync();

    public Task<List<AccessLog>> GetLogAsync(string patientId, int skip, int limit) =>
        _log.Find(l => l.PatientId == patientId && l.ActorId != patientId)
            .SortByDescending(l => l.At).ThenByDescending(l => l.Id).Skip(skip).Limit(limit).ToListAsync();
}
