using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Data;

/// <summary>
/// F18 – the interaction table. A small set of well-known pairs for this course project, NOT a complete or
/// clinically reviewed list. Existing rows are left alone, so corrections made in the database are kept.
/// </summary>
public static class InteractionSeeder
{
    private static readonly (string First, string Second, AlertSeverity Severity, string Description)[] Pairs =
    [
        ("Warfarin", "Ibuprofen", AlertSeverity.Severe, "Higher risk of serious bleeding."),
        ("Warfarin", "Aspirin", AlertSeverity.Severe, "Higher risk of serious bleeding."),
        ("Warfarin", "Paracetamol", AlertSeverity.Moderate, "Regular use can increase the effect of warfarin; check the INR."),
        ("Warfarin", "Omeprazole", AlertSeverity.Mild, "May slightly increase the effect of warfarin."),
        ("Clopidogrel", "Omeprazole", AlertSeverity.Moderate, "Omeprazole can make clopidogrel less effective."),
        ("Ibuprofen", "Aspirin", AlertSeverity.Moderate, "Higher risk of stomach bleeding; ibuprofen can weaken low-dose aspirin."),
        ("Simvastatin", "Clarithromycin", AlertSeverity.Severe, "Risk of severe muscle damage."),
        ("Sildenafil", "Nitroglycerin", AlertSeverity.Severe, "Risk of a dangerous drop in blood pressure."),
        ("Methotrexate", "Ibuprofen", AlertSeverity.Severe, "Ibuprofen can raise methotrexate to toxic levels."),
        ("Lisinopril", "Spironolactone", AlertSeverity.Moderate, "Risk of high potassium.")
    ];

    public static async Task SeedAsync(MongoDbContext context)
    {
        foreach (var pair in Pairs)
        {
            var (a, b) = DrugInteraction.Pair(pair.First, pair.Second);
            await context.DrugInteractions.UpdateOneAsync(i => i.GenericA == a && i.GenericB == b,
                Builders<DrugInteraction>.Update
                    .SetOnInsert(i => i.Severity, pair.Severity)
                    .SetOnInsert(i => i.Description, pair.Description),
                new UpdateOptions { IsUpsert = true });
        }
    }
}
