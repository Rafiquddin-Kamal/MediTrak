using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

/// <summary>All MongoDB queries for allergies, chronic conditions and surgeries.</summary>
public class MedicalHistoryRepository : IMedicalHistoryRepository
{
    private readonly IMongoCollection<MedicalHistoryItem> _items;

    public MedicalHistoryRepository(MongoDbContext context)
    {
        _items = context.MedicalHistory;
    }

    public async Task<MedicalHistoryItem?> GetByIdAsync(string id) =>
        await _items.Find(h => h.Id == id).FirstOrDefaultAsync();

    public Task<List<MedicalHistoryItem>> GetByPatientAsync(string patientId) =>
        _items.Find(h => h.PatientId == patientId)
              .SortByDescending(h => h.CreatedAt)
              .ToListAsync();

    public Task<List<MedicalHistoryItem>> GetActiveAllergiesAsync(string patientId) =>
        _items.Find(h => h.PatientId == patientId
                         && h.Type == HistoryItemType.Allergy
                         && h.Status == HistoryItemStatus.Active)
              .SortBy(h => h.Description)
              .ToListAsync();

    public async Task<bool> ActiveDuplicateExistsAsync(string patientId, HistoryItemType type, string normalizedDescription, string? excludeId = null)
    {
        var filter = Builders<MedicalHistoryItem>.Filter.And(
            Builders<MedicalHistoryItem>.Filter.Eq(h => h.PatientId, patientId),
            Builders<MedicalHistoryItem>.Filter.Eq(h => h.Type, type),
            Builders<MedicalHistoryItem>.Filter.Eq(h => h.NormalizedDescription, normalizedDescription),
            Builders<MedicalHistoryItem>.Filter.Eq(h => h.Status, HistoryItemStatus.Active));

        if (!string.IsNullOrEmpty(excludeId))
            filter &= Builders<MedicalHistoryItem>.Filter.Ne(h => h.Id, excludeId);

        return await _items.Find(filter).AnyAsync();
    }

    public async Task<bool> CreateAsync(MedicalHistoryItem item)
    {
        try
        {
            await _items.InsertOneAsync(item);
            return true;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    public async Task<bool> UpdateDetailsAsync(MedicalHistoryItem item, string doctorId, DateTime editableIfCreatedAfterUtc)
    {
        var filter = Builders<MedicalHistoryItem>.Filter.And(
            Builders<MedicalHistoryItem>.Filter.Eq(h => h.Id, item.Id),
            Builders<MedicalHistoryItem>.Filter.Eq(h => h.RecordedByDoctorId, doctorId),
            Builders<MedicalHistoryItem>.Filter.Eq(h => h.Status, HistoryItemStatus.Active),
            Builders<MedicalHistoryItem>.Filter.Gt(h => h.CreatedAt, editableIfCreatedAfterUtc));

        var update = Builders<MedicalHistoryItem>.Update
            .Set(h => h.Description, item.Description)
            .Set(h => h.NormalizedDescription, item.NormalizedDescription)
            .Set(h => h.Severity, item.Severity)
            .Set(h => h.Reaction, item.Reaction)
            .Set(h => h.OnsetDate, item.OnsetDate)
            .Set(h => h.Notes, item.Notes)
            .Set(h => h.UpdatedAt, item.UpdatedAt);

        try
        {
            var result = await _items.UpdateOneAsync(filter, update);
            return result.MatchedCount == 1;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    public async Task<bool> ResolveAsync(string id, string resolvedByName, DateTime resolvedAtUtc)
    {
        var filter = Builders<MedicalHistoryItem>.Filter.And(
            Builders<MedicalHistoryItem>.Filter.Eq(h => h.Id, id),
            Builders<MedicalHistoryItem>.Filter.Eq(h => h.Status, HistoryItemStatus.Active));

        var update = Builders<MedicalHistoryItem>.Update
            .Set(h => h.Status, HistoryItemStatus.Resolved)
            .Set(h => h.ResolvedAt, resolvedAtUtc)
            .Set(h => h.ResolvedByName, resolvedByName);

        var result = await _items.UpdateOneAsync(filter, update);
        return result.MatchedCount == 1;
    }
}
