using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

/// <summary>All MongoDB queries for visit records (encounters).</summary>
public class EncounterRepository : IEncounterRepository
{
    private readonly IMongoCollection<Encounter> _encounters;

    public EncounterRepository(MongoDbContext context)
    {
        _encounters = context.Encounters;
    }

    public async Task<Encounter?> GetByIdAsync(string id) =>
        await _encounters.Find(e => e.Id == id).FirstOrDefaultAsync();

    public Task<List<Encounter>> GetByPatientAsync(string patientId) =>
        _encounters.Find(e => e.PatientId == patientId)
                   .SortByDescending(e => e.VisitDate)
                   .ToListAsync();

    public Task CreateAsync(Encounter encounter) => _encounters.InsertOneAsync(encounter);

    public async Task<bool> UpdateClinicalFieldsAsync(Encounter encounter, string doctorId, DateTime editableIfCreatedAfterUtc)
    {
        var filter = Builders<Encounter>.Filter.And(
            Builders<Encounter>.Filter.Eq(e => e.Id, encounter.Id),
            Builders<Encounter>.Filter.Eq(e => e.DoctorId, doctorId),
            Builders<Encounter>.Filter.Gt(e => e.CreatedAt, editableIfCreatedAfterUtc));

        var update = Builders<Encounter>.Update
            .Set(e => e.VisitDate, encounter.VisitDate)
            .Set(e => e.ChiefComplaint, encounter.ChiefComplaint)
            .Set(e => e.Notes, encounter.Notes)
            .Set(e => e.Vitals, encounter.Vitals)
            .Set(e => e.DiagnosisCode, encounter.DiagnosisCode)
            .Set(e => e.DiagnosisDescription, encounter.DiagnosisDescription)
            .Set(e => e.UpdatedAt, encounter.UpdatedAt);

        var result = await _encounters.UpdateOneAsync(filter, update);
        return result.MatchedCount == 1;
    }
}
