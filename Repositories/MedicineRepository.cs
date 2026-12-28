using System.Text.RegularExpressions;
using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Bson;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

/// <summary>F15 – all MongoDB queries for the medicine catalog.</summary>
public class MedicineRepository : IMedicineRepository
{
    private readonly IMongoCollection<Medicine> _medicines;

    public MedicineRepository(MongoDbContext context) => _medicines = context.Medicines;

    public async Task<Medicine?> GetByIdAsync(string id) =>
        await _medicines.Find(m => m.Id == id).FirstOrDefaultAsync();

    public Task<List<Medicine>> GetByIdsAsync(IReadOnlyCollection<string> ids) =>
        _medicines.Find(Builders<Medicine>.Filter.In(m => m.Id, ids)).ToListAsync();

    public Task<List<Medicine>> SearchAsync(string? text, bool includeInactive)
    {
        var filters = Builders<Medicine>.Filter;
        var filter = filters.Empty;

        if (!string.IsNullOrWhiteSpace(text))
        {
            // Escaped, so characters such as "(" or "." are searched for literally.
            var contains = new BsonRegularExpression(Regex.Escape(Medicine.NormalizeName(text)));
            filter &= filters.Regex(m => m.NormalizedGenericName, contains) |
                      filters.Regex(m => m.NormalizedBrandName, contains);
        }

        if (!includeInactive)
            filter &= filters.Eq(m => m.IsActive, true);

        return _medicines.Find(filter)
            .SortBy(m => m.NormalizedGenericName).ThenBy(m => m.NormalizedBrandName).ThenBy(m => m.NormalizedStrength)
            .ToListAsync();
    }

    public Task<List<Medicine>> GetEquivalentsAsync(string normalizedGenericName, string normalizedStrength, MedicineForm form) =>
        _medicines.Find(m => m.NormalizedGenericName == normalizedGenericName && m.NormalizedStrength == normalizedStrength &&
                             m.Form == form && m.IsActive)
            .SortBy(m => m.NormalizedBrandName).ToListAsync();

    public async Task<bool> CreateAsync(Medicine medicine)
    {
        try
        {
            await _medicines.InsertOneAsync(medicine);
            return true;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    public async Task<bool> UpdateDetailsAsync(Medicine medicine)
    {
        var update = Builders<Medicine>.Update
            .Set(m => m.GenericName, medicine.GenericName)
            .Set(m => m.BrandName, medicine.BrandName)
            .Set(m => m.Strength, medicine.Strength)
            .Set(m => m.Form, medicine.Form)
            .Set(m => m.DrugGroup, medicine.DrugGroup)
            .Set(m => m.NormalizedGenericName, medicine.NormalizedGenericName)
            .Set(m => m.NormalizedBrandName, medicine.NormalizedBrandName)
            .Set(m => m.NormalizedStrength, medicine.NormalizedStrength)
            .Set(m => m.UpdatedAt, medicine.UpdatedAt);

        try
        {
            var result = await _medicines.UpdateOneAsync(m => m.Id == medicine.Id, update);
            return result.MatchedCount == 1;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    public async Task<bool> SetActiveAsync(string id, bool isActive, DateTime updatedAtUtc)
    {
        var result = await _medicines.UpdateOneAsync(m => m.Id == id, Builders<Medicine>.Update
            .Set(m => m.IsActive, isActive)
            .Set(m => m.UpdatedAt, updatedAtUtc));
        return result.MatchedCount == 1;
    }
}
