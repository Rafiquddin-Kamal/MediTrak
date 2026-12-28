using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public interface IDrugInteractionRepository
{
    /// <summary>Every known interaction in which both medicines are in the list (normalized generic names).</summary>
    Task<List<DrugInteraction>> GetAmongAsync(IReadOnlyCollection<string> normalizedGenerics);
}
