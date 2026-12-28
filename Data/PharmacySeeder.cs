using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Data;

/// <summary>
/// F15 – Development-only demo pharmacies, medicines and stock. Everything is inserted only if it is missing,
/// so restarting the app never overwrites stock that was changed while trying it out.
/// </summary>
public static class PharmacySeeder
{
    private const string FirstPharmacy = "MediTrak Demo Pharmacy";
    private const string SecondPharmacy = "MediTrak Gulshan Pharmacy";

    private static readonly (string Generic, string Brand, string Strength, MedicineForm Form, string? Group)[] Medicines =
    [
        ("Paracetamol", "Napa", "500 mg", MedicineForm.Tablet, null),
        ("Paracetamol", "Ace", "500 mg", MedicineForm.Tablet, null),
        ("Paracetamol", "Napa Extend", "665 mg", MedicineForm.Tablet, null),
        ("Amoxicillin", "Moxacil", "500 mg", MedicineForm.Capsule, "Penicillin"),
        ("Metformin", "Comet", "500 mg", MedicineForm.Tablet, null),
        ("Omeprazole", "Seclo", "20 mg", MedicineForm.Capsule, null),
        ("Ibuprofen", "Inflam", "400 mg", MedicineForm.Tablet, "NSAID"),
        ("Warfarin", "Warin", "5 mg", MedicineForm.Tablet, null)
    ];

    /// <summary>Includes an expired batch, a low stock level, and a brand that only one pharmacy has.</summary>
    private static readonly (string Pharmacy, string Brand, string Batch, int Quantity, int ExpiresInDays)[] Stock =
    [
        (FirstPharmacy, "Napa", "NAP-001", 40, 60),
        (FirstPharmacy, "Napa", "NAP-002", 200, 365),
        (FirstPharmacy, "Moxacil", "MOX-001", 100, 180),
        (FirstPharmacy, "Seclo", "SEC-OLD", 50, -10),
        (FirstPharmacy, "Seclo", "SEC-001", 12, 200),
        (FirstPharmacy, "Inflam", "INF-001", 150, 300),
        (SecondPharmacy, "Ace", "ACE-001", 300, 240),
        (SecondPharmacy, "Comet", "COM-001", 180, 270),
        (SecondPharmacy, "Seclo", "SEC-101", 90, 150),
        (SecondPharmacy, "Warin", "WAR-001", 60, 220)
    ];

    public static async Task SeedAsync(MongoDbContext context, TimeProvider clock, ClinicTime clinicTime, ILogger logger)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var today = clinicTime.ToLocal(now).Date;
        var upsert = new UpdateOptions { IsUpsert = true };

        await context.Pharmacies.UpdateOneAsync(p => p.Name == SecondPharmacy, Builders<Pharmacy>.Update
            .SetOnInsert(p => p.Address, "Gulshan, Dhaka, Bangladesh")
            .SetOnInsert(p => p.Phone, "+880 2 0000 0002")
            .SetOnInsert(p => p.IsActive, true)
            .SetOnInsert(p => p.CreatedAt, now), upsert);

        foreach (var m in Medicines)
        {
            var (generic, brand, strength) = (Medicine.NormalizeName(m.Generic), Medicine.NormalizeName(m.Brand), Medicine.NormalizeStrength(m.Strength));
            await context.Medicines.UpdateOneAsync(
                x => x.NormalizedGenericName == generic && x.NormalizedStrength == strength && x.NormalizedBrandName == brand && x.Form == m.Form,
                Builders<Medicine>.Update
                    .SetOnInsert(x => x.GenericName, m.Generic)
                    .SetOnInsert(x => x.BrandName, m.Brand)
                    .SetOnInsert(x => x.Strength, m.Strength)
                    .SetOnInsert(x => x.DrugGroup, m.Group)
                    .SetOnInsert(x => x.IsActive, true)
                    .SetOnInsert(x => x.CreatedAt, now), upsert);
        }

        var pharmacyIds = (await context.Pharmacies.Find(p => p.Name == FirstPharmacy || p.Name == SecondPharmacy).ToListAsync())
            .ToDictionary(p => p.Name, p => p.Id!);
        var brands = Medicines.Select(m => Medicine.NormalizeName(m.Brand)).ToList();
        var medicineIds = (await context.Medicines.Find(m => brands.Contains(m.NormalizedBrandName)).ToListAsync())
            .GroupBy(m => m.NormalizedBrandName).ToDictionary(g => g.Key, g => g.First().Id!);

        foreach (var s in Stock)
        {
            var (pharmacyId, medicineId) = (pharmacyIds[s.Pharmacy], medicineIds[Medicine.NormalizeName(s.Brand)]);
            await context.InventoryBatches.UpdateOneAsync(
                b => b.PharmacyId == pharmacyId && b.MedicineId == medicineId && b.BatchNumber == s.Batch,
                Builders<InventoryBatch>.Update
                    .SetOnInsert(b => b.Quantity, s.Quantity)
                    .SetOnInsert(b => b.ExpiryDate, DateTime.SpecifyKind(today.AddDays(s.ExpiresInDays), DateTimeKind.Utc))
                    .SetOnInsert(b => b.CreatedAt, now), upsert);
        }

        await AssignAsync("pharmacist@meditrack.local", pharmacyIds[FirstPharmacy]);
        await AssignAsync("pharmacist2@meditrack.local", pharmacyIds[SecondPharmacy]);
        logger.LogInformation("Verified demo pharmacies, medicines and stock.");

        async Task AssignAsync(string email, string pharmacyId)
        {
            var user = await context.Users.Find(u => u.Email == email && u.Role == Role.Pharmacist).FirstOrDefaultAsync();
            if (user?.Id is null) return;
            await context.PharmacistProfiles.UpdateOneAsync(p => p.Id == user.Id, Builders<PharmacistProfile>.Update
                .SetOnInsert(p => p.PharmacyId, pharmacyId)
                .SetOnInsert(p => p.CreatedAt, now), upsert);
        }
    }
}
