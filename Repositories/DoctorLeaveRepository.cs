using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

public sealed class DoctorLeaveRepository : IDoctorLeaveRepository
{
    private readonly IMongoCollection<DoctorLeaveCase> _cases;
    private readonly IMongoCollection<DoctorLeavePeriod> _periods;
    public DoctorLeaveRepository(MongoDbContext context) { _cases = context.DoctorLeaveCases; _periods = context.DoctorLeavePeriods; }

    public async Task CreateLeavePeriodIfAbsentAsync(DoctorLeavePeriod period)
    {
        try
        {
            await _periods.UpdateOneAsync(x => x.DoctorId == period.DoctorId && x.StartUtc == period.StartUtc && x.EndUtc == period.EndUtc,
                Builders<DoctorLeavePeriod>.Update.SetOnInsert(x => x.DoctorId, period.DoctorId)
                    .SetOnInsert(x => x.StartUtc, period.StartUtc).SetOnInsert(x => x.EndUtc, period.EndUtc)
                    .SetOnInsert(x => x.Reason, period.Reason).SetOnInsert(x => x.CreatedAt, period.CreatedAt),
                new UpdateOptions { IsUpsert = true });
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey) { }
    }

    public Task<List<DoctorLeavePeriod>> GetOverlappingLeavePeriodsAsync(string doctorId, DateTime fromUtc, DateTime toUtc) =>
        _periods.Find(x => x.DoctorId == doctorId && x.StartUtc < toUtc && x.EndUtc > fromUtc).ToListAsync();

    public async Task<bool> CreateIfAbsentAsync(DoctorLeaveCase item)
    {
        try
        {
            var result = await _cases.UpdateOneAsync(x => x.AppointmentId == item.AppointmentId && x.OriginalStartUtc == item.OriginalStartUtc,
                Builders<DoctorLeaveCase>.Update.SetOnInsert(x => x.DoctorId, item.DoctorId)
                    .SetOnInsert(x => x.PatientId, item.PatientId).SetOnInsert(x => x.Reason, item.Reason)
                    .SetOnInsert(x => x.OriginalStartUtc, item.OriginalStartUtc).SetOnInsert(x => x.CreatedAt, item.CreatedAt)
                    .SetOnInsert(x => x.DeadlineUtc, item.DeadlineUtc).SetOnInsert(x => x.AlternativeSlotIds, item.AlternativeSlotIds)
                    .SetOnInsert(x => x.Status, DoctorLeaveCaseStatus.Pending), new UpdateOptions { IsUpsert = true });
            return result.UpsertedId is not null;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        { return false; }
    }
    public async Task<DoctorLeaveCase?> GetByIdAsync(string id) => await _cases.Find(x => x.Id == id).FirstOrDefaultAsync();
    public Task<bool> HasOpenCaseAsync(string appointmentId, DateTime startUtc) => _cases.Find(x => x.AppointmentId == appointmentId &&
        x.OriginalStartUtc == startUtc && (x.Status == DoctorLeaveCaseStatus.Pending || x.Status == DoctorLeaveCaseStatus.Escalated)).AnyAsync();
    public Task<List<DoctorLeaveCase>> GetForPatientAsync(string patientId) => _cases.Find(x => x.PatientId == patientId &&
        (x.Status == DoctorLeaveCaseStatus.Pending || x.Status == DoctorLeaveCaseStatus.Escalated)).SortBy(x => x.OriginalStartUtc).ToListAsync();
    public Task<List<DoctorLeaveCase>> GetEscalatedAsync() => _cases.Find(x => x.Status == DoctorLeaveCaseStatus.Escalated).SortBy(x => x.DeadlineUtc).ToListAsync();
    public Task<List<DoctorLeaveCase>> GetOverdueAsync(DateTime nowUtc) => _cases.Find(x => x.Status == DoctorLeaveCaseStatus.Pending && x.DeadlineUtc <= nowUtc).ToListAsync();
    public async Task<bool> TryEscalateAsync(string id, DateTime nowUtc)
    {
        var r = await _cases.UpdateOneAsync(x => x.Id == id && x.Status == DoctorLeaveCaseStatus.Pending && x.DeadlineUtc <= nowUtc,
            Builders<DoctorLeaveCase>.Update.Set(x => x.Status, DoctorLeaveCaseStatus.Escalated).Set(x => x.EscalatedAt, nowUtc));
        return r.ModifiedCount == 1;
    }
    public async Task<bool> ResolveAsync(string id, DoctorLeaveCaseStatus status, DateTime nowUtc)
    {
        var r = await _cases.UpdateOneAsync(x => x.Id == id && (x.Status == DoctorLeaveCaseStatus.Pending || x.Status == DoctorLeaveCaseStatus.Escalated),
            Builders<DoctorLeaveCase>.Update.Set(x => x.Status, status).Set(x => x.ResolvedAt, nowUtc));
        return r.ModifiedCount == 1;
    }
}
