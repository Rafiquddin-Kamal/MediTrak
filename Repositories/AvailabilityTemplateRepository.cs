using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

public sealed class AvailabilityTemplateRepository : IAvailabilityTemplateRepository
{
    private readonly IMongoCollection<AvailabilityTemplate> _templates;

    public AvailabilityTemplateRepository(MongoDbContext context) => _templates = context.AvailabilityTemplates;

    public async Task<AvailabilityTemplate?> GetByIdAsync(string id) =>
        await _templates.Find(t => t.Id == id).FirstOrDefaultAsync().ConfigureAwait(false);

    public Task<List<AvailabilityTemplate>> GetByDoctorAsync(string doctorId, bool activeOnly = false)
    {
        var filter = Builders<AvailabilityTemplate>.Filter.Eq(t => t.DoctorId, doctorId);
        if (activeOnly) filter &= Builders<AvailabilityTemplate>.Filter.Eq(t => t.IsActive, true);
        return _templates.Find(filter).SortBy(t => t.DayOfWeek).ThenBy(t => t.StartTime).ToListAsync();
    }

    public Task<List<AvailabilityTemplate>> GetActiveByDoctorAsync(string doctorId) =>
        GetByDoctorAsync(doctorId, activeOnly: true);

    public Task CreateAsync(AvailabilityTemplate template) => _templates.InsertOneAsync(template);

    public async Task<bool> DeleteAsync(string templateId, string doctorId)
    {
        var result = await _templates.DeleteOneAsync(t => t.Id == templateId && t.DoctorId == doctorId).ConfigureAwait(false);
        return result.DeletedCount == 1;
    }

    public async Task ReplaceAsync(AvailabilityTemplate template)
    {
        if (string.IsNullOrWhiteSpace(template.Id))
            throw new ArgumentException("An availability template ID is required.", nameof(template));

        var result = await _templates.ReplaceOneAsync(
            t => t.Id == template.Id && t.DoctorId == template.DoctorId,
            template).ConfigureAwait(false);

        if (result.MatchedCount == 0)
            throw new InvalidOperationException("The availability template could not be found for this doctor.");
    }
}
