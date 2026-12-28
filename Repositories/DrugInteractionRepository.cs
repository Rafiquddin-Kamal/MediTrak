using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

/// <summary>F18 – MongoDB queries for the interaction table.</summary>
public class DrugInteractionRepository : IDrugInteractionRepository
{
    private readonly IMongoCollection<DrugInteraction> _interactions;

    public DrugInteractionRepository(MongoDbContext context) => _interactions = context.DrugInteractions;

    public Task<List<DrugInteraction>> GetAmongAsync(IReadOnlyCollection<string> normalizedGenerics) =>
        _interactions.Find(Builders<DrugInteraction>.Filter.In(i => i.GenericA, normalizedGenerics) &
                           Builders<DrugInteraction>.Filter.In(i => i.GenericB, normalizedGenerics)).ToListAsync();
}
