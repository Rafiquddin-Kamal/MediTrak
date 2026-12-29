using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

public sealed class FeedbackRepository : IFeedbackRepository
{
    private const int IllegalOperationCode = 20;
    private readonly IMongoClient _client;
    private readonly IMongoCollection<Feedback> _feedback;
    private readonly IMongoCollection<DoctorProfile> _doctors;

    public FeedbackRepository(MongoDbContext context)
    {
        _client = context.Client;
        _feedback = context.Feedback;
        _doctors = context.DoctorProfiles;
    }

    public async Task<Feedback?> GetByIdAsync(string id) => await _feedback.Find(f => f.Id == id).FirstOrDefaultAsync();

    public async Task<Feedback?> GetByAppointmentAsync(string appointmentId) =>
        await _feedback.Find(f => f.AppointmentId == appointmentId).FirstOrDefaultAsync();

    public Task<List<Feedback>> GetForPatientAsync(string patientId) => _feedback.Find(f => f.PatientId == patientId).ToListAsync();

    public Task<List<Feedback>> GetVisibleForDoctorAsync(string doctorId, int skip, int limit) =>
        _feedback.Find(f => f.DoctorId == doctorId && f.IsHidden == false).SortByDescending(f => f.CreatedAt).ThenByDescending(f => f.Id)
            .Skip(skip).Limit(limit).ToListAsync();

    public Task<List<Feedback>> GetForModerationAsync(bool hidden, int skip, int limit) =>
        _feedback.Find(f => f.IsHidden == hidden).SortByDescending(f => f.CreatedAt).ThenByDescending(f => f.Id)
            .Skip(skip).Limit(limit).ToListAsync();

    public Task<FeedbackWriteResult> AddAsync(Feedback feedback) => WriteAsync(feedback.DoctorId, async (session, ct) =>
    {
        await _feedback.InsertOneAsync(session, feedback, cancellationToken: ct);
        return true;
    });

    public Task<FeedbackWriteResult> HideAsync(Feedback feedback, string reason, string adminId, string adminName, DateTime nowUtc) =>
        ModerateAsync(feedback, hide: true, Builders<Feedback>.Update.Set(f => f.HiddenReason, reason), adminId, adminName, nowUtc);

    public Task<FeedbackWriteResult> RestoreAsync(Feedback feedback, string adminId, string adminName, DateTime nowUtc) =>
        ModerateAsync(feedback, hide: false, null, adminId, adminName, nowUtc);

    private Task<FeedbackWriteResult> ModerateAsync(Feedback feedback, bool hide, UpdateDefinition<Feedback>? extra, string adminId, string adminName, DateTime nowUtc)
    {
        var update = Builders<Feedback>.Update.Set(f => f.IsHidden, hide).Set(f => f.ModeratedByUserId, adminId)
            .Set(f => f.ModeratedByName, adminName).Set(f => f.ModeratedAt, nowUtc);
        if (extra is not null) update = Builders<Feedback>.Update.Combine(update, extra);
        return WriteAsync(feedback.DoctorId, async (session, ct) =>
            (await _feedback.UpdateOneAsync(session, f => f.Id == feedback.Id && f.IsHidden == !hide, update, cancellationToken: ct)).ModifiedCount == 1);
    }

    /// <summary>
    /// Runs the change and the recalculation together. Each change moves the review count by one, so two simultaneous
    /// changes for one doctor both write that profile: MongoDB stops one of them, and the driver runs it again on fresh data.
    /// </summary>
    private async Task<FeedbackWriteResult> WriteAsync(string doctorId, Func<IClientSessionHandle, CancellationToken, Task<bool>> change)
    {
        try
        {
            using var session = await _client.StartSessionAsync();
            return await session.WithTransactionAsync(async (s, ct) =>
            {
                if (!await change(s, ct)) return FeedbackWriteResult.Conflict;
                var totals = await _feedback.Aggregate(s).Match(f => f.DoctorId == doctorId && f.IsHidden == false)
                    .Group(f => f.DoctorId, g => new { Average = g.Average(f => f.Rating), Count = g.Count() }).FirstOrDefaultAsync(ct);
                await _doctors.UpdateOneAsync(s, d => d.Id == doctorId, Builders<DoctorProfile>.Update
                    .Set(d => d.RatingAverage, totals?.Average ?? 0).Set(d => d.RatingCount, totals?.Count ?? 0), cancellationToken: ct);
                return FeedbackWriteResult.Saved;
            });
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey) { return FeedbackWriteResult.Conflict; }
        catch (MongoCommandException ex) when (ex.Code == IllegalOperationCode) { return FeedbackWriteResult.TransactionsUnsupported; }
        catch (NotSupportedException) { return FeedbackWriteResult.TransactionsUnsupported; }
    }
}
