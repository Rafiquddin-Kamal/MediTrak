using MediTrack.Web.Models;
using MediTrack.Web.Repositories;

namespace MediTrack.Web.Services;

/// <summary>F18 – Drug Interaction &amp; Allergy Alerts.</summary>
public interface IPrescriptionSafetyService
{
    /// <summary>Every warning for giving these medicines to this patient, most severe first.</summary>
    Task<IReadOnlyList<InteractionAlert>> CheckAsync(string patientId, IReadOnlyList<Medicine> medicines);
}

/// <summary>
/// F18 business rules:
///  - each medicine's generic name, brand name and drug group is compared with the patient's active allergies,
///    ignoring case; resolved allergies are ignored (F8 returns only active ones);
///  - each pair of medicines on the prescription is looked up in the interaction table, in either order;
///  - a combination product ("A + B") is checked for each of its ingredients;
///  - an allergy alert has the severity of the allergy, an interaction alert that of the table.
/// Whether every alert was acknowledged is decided in PrescriptionService, when the prescription is saved.
/// </summary>
public class PrescriptionSafetyService : IPrescriptionSafetyService
{
    private readonly IHealthRecordService _records;
    private readonly IDrugInteractionRepository _interactions;

    public PrescriptionSafetyService(IHealthRecordService records, IDrugInteractionRepository interactions)
    {
        _records = records;
        _interactions = interactions;
    }

    public async Task<IReadOnlyList<InteractionAlert>> CheckAsync(string patientId, IReadOnlyList<Medicine> medicines)
    {
        var alerts = new List<InteractionAlert>();

        foreach (var allergy in await _records.GetActiveAllergiesAsync(patientId))
            foreach (var medicine in medicines.Where(m => Matches(allergy.Description, m)))
                alerts.Add(new InteractionAlert
                {
                    Key = $"allergy|{allergy.Id}|{medicine.Id}",
                    Kind = AlertKind.Allergy,
                    Severity = ToAlertSeverity(allergy.Severity),
                    Message = $"The patient is allergic to {allergy.Description}" +
                              (string.IsNullOrWhiteSpace(allergy.Reaction) ? "" : $" ({allergy.Reaction})") +
                              $". {medicine.DisplayName} contains {medicine.GenericName}" +
                              (medicine.DrugGroup is null ? "." : $", drug group {medicine.DrugGroup}.")
                });

        var ingredients = medicines.ToDictionary(m => m, m => Ingredients(m.GenericName));
        var known = (await _interactions.GetAmongAsync(ingredients.Values.SelectMany(i => i).Distinct().ToList()))
            .ToDictionary(i => (i.GenericA, i.GenericB));

        for (var i = 0; i < medicines.Count; i++)
            for (var j = i + 1; j < medicines.Count; j++)
                foreach (var a in ingredients[medicines[i]])
                    foreach (var b in ingredients[medicines[j]])
                        if (known.TryGetValue(DrugInteraction.Pair(a, b), out var found))
                        {
                            var ids = new[] { medicines[i].Id, medicines[j].Id }.Order(StringComparer.Ordinal);
                            alerts.Add(new InteractionAlert
                            {
                                Key = $"interaction|{found.Id}|{string.Join('|', ids)}",
                                Kind = AlertKind.Interaction,
                                Severity = found.Severity,
                                Message = $"{medicines[i].DisplayName} and {medicines[j].DisplayName}: {found.Description}"
                            });
                        }

        return alerts.DistinctBy(a => a.Key).OrderByDescending(a => a.Severity).ThenBy(a => a.Kind).ToList();
    }

    private static List<string> Ingredients(string genericName) =>
        genericName.Split(['+', '/'], StringSplitOptions.RemoveEmptyEntries)
            .Select(Medicine.NormalizeName).Where(n => n.Length > 0).Distinct().ToList();

    /// <summary>
    /// Whole words in either direction: "Penicillin (injection)" matches the group "Penicillin", and "Amoxicillin"
    /// matches the generic "Amoxicillin + Clavulanic acid". "Iron" does not match "Spironolactone".
    /// </summary>
    private static bool Matches(string allergy, Medicine medicine)
    {
        var text = Words(allergy);
        return new[] { medicine.GenericName, medicine.BrandName, medicine.DrugGroup }
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => Words(name!))
            .Any(name => text.Contains(name, StringComparison.Ordinal) || name.Contains(text, StringComparison.Ordinal));
    }

    /// <summary>Lower-case words with a space around each, so that Contains only matches whole words.</summary>
    private static string Words(string text)
    {
        var letters = new string(text.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray());
        return $" {string.Join(' ', letters.Split(' ', StringSplitOptions.RemoveEmptyEntries))} ";
    }

    /// <summary>An allergy without a recorded severity is treated as severe, to be safe.</summary>
    private static AlertSeverity ToAlertSeverity(AllergySeverity? severity) => severity switch
    {
        AllergySeverity.Mild => AlertSeverity.Mild,
        AllergySeverity.Moderate => AlertSeverity.Moderate,
        _ => AlertSeverity.Severe
    };
}
