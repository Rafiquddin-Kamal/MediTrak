using MediTrack.Web.Models;
using MediTrack.Web.Services;
using MongoDB.Driver;

namespace MediTrack.Web.Data;

public static class DbSeeder
{
    public static async Task SeedAsync(IServiceProvider services, IConfiguration config, bool isDevelopment)
    {
        using var scope = services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<MongoDbContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("MediTrack.Startup");

        // 1. Fail fast, with a clear message, if the cluster cannot be reached.
        await MongoConnectionCheck.VerifyAsync(context, logger);

        // 2. Indexes. MongoDB has no schema, so business rules such as "unique email" are enforced
        //    with indexes created from code on every start (creating an existing index does nothing).
        await CreateIndexesAsync(context);

        if (!isDevelopment) return;

        // 3. Development only: demo accounts and sample history.
        var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
        await SeedUsersAsync(config, auth, logger);
        await SeedSampleHistoryAsync(context, logger);
    }

    private static async Task CreateIndexesAsync(MongoDbContext context)
    {
        // Users: one account per email address (emails are stored lower-case).
        await context.Users.Indexes.CreateOneAsync(new CreateIndexModel<User>(
            Builders<User>.IndexKeys.Ascending(u => u.Email),
            new CreateIndexOptions { Unique = true, Name = "ux_users_email" }));

        // F8 – visits are always listed per patient, newest first.
        await context.Encounters.Indexes.CreateManyAsync(new[]
        {
            new CreateIndexModel<Encounter>(
                Builders<Encounter>.IndexKeys.Ascending(e => e.PatientId).Descending(e => e.VisitDate),
                new CreateIndexOptions { Name = "ix_encounters_patient_visitDate" }),
            new CreateIndexModel<Encounter>(
                Builders<Encounter>.IndexKeys.Ascending(e => e.DoctorId).Descending(e => e.CreatedAt),
                new CreateIndexOptions { Name = "ix_encounters_doctor_createdAt" })
        });

        // F8 – no two ACTIVE entries of the same type and description for one patient
        //      (a resolved entry may be recorded again later).
        await context.MedicalHistory.Indexes.CreateManyAsync(new[]
        {
            new CreateIndexModel<MedicalHistoryItem>(
                Builders<MedicalHistoryItem>.IndexKeys.Ascending(h => h.PatientId).Ascending(h => h.Type).Ascending(h => h.Status),
                new CreateIndexOptions { Name = "ix_history_patient_type_status" }),
            new CreateIndexModel<MedicalHistoryItem>(
                Builders<MedicalHistoryItem>.IndexKeys
                    .Ascending(h => h.PatientId)
                    .Ascending(h => h.Type)
                    .Ascending(h => h.NormalizedDescription),
                new CreateIndexOptions<MedicalHistoryItem>
                {
                    Name = "ux_history_active_entry",
                    Unique = true,
                    PartialFilterExpression = Builders<MedicalHistoryItem>.Filter.Eq(h => h.Status, HistoryItemStatus.Active)
                })
        });
    }

    private static async Task SeedUsersAsync(IConfiguration config, IAuthService auth, ILogger logger)
    {
        var seeds = config.GetSection("SeedUsers").GetChildren().ToList();

        // Older configuration used a single "SeedUser" section.
        var legacy = config.GetSection("SeedUser");
        if (legacy.Exists())
            seeds.Add(legacy);

        foreach (var seed in seeds)
        {
            var email = seed["Email"];
            var password = seed["Password"];
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password)) continue;
            if (await auth.EmailExistsAsync(email)) continue;

            var role = Enum.TryParse<Role>(seed["Role"], ignoreCase: true, out var parsed) ? parsed : Role.Patient;
            await auth.CreateUserAsync(seed["Name"] ?? "Demo User", email, password, role);
            logger.LogInformation("Created demo {Role} account {Email}.", role, email);
        }
    }

    /// <summary>Gives the demo patient an allergy and a chronic condition so the F8 pages are not empty.</summary>
    private static async Task SeedSampleHistoryAsync(MongoDbContext context, ILogger logger)
    {
        var patient = await context.Users.Find(u => u.Email == "patient@meditrack.local").FirstOrDefaultAsync();
        var doctor = await context.Users.Find(u => u.Email == "doctor@meditrack.local").FirstOrDefaultAsync();
        if (patient?.Id is null || doctor?.Id is null) return;

        if (await context.MedicalHistory.Find(h => h.PatientId == patient.Id).AnyAsync()) return;

        // Created 2 days ago, so these sample entries are already outside the 24-hour edit window.
        var created = DateTime.UtcNow.AddDays(-2);
        var items = new[]
        {
            new MedicalHistoryItem
            {
                PatientId = patient.Id,
                Type = HistoryItemType.Allergy,
                Description = "Penicillin",
                NormalizedDescription = MedicalHistoryItem.Normalize("Penicillin"),
                Severity = AllergySeverity.Severe,
                Reaction = "Hives and swelling",
                OnsetDate = new DateTime(2019, 3, 1, 0, 0, 0, DateTimeKind.Utc),
                RecordedByDoctorId = doctor.Id,
                RecordedByName = doctor.Name,
                CreatedAt = created
            },
            new MedicalHistoryItem
            {
                PatientId = patient.Id,
                Type = HistoryItemType.ChronicCondition,
                Description = "Type 2 diabetes mellitus",
                NormalizedDescription = MedicalHistoryItem.Normalize("Type 2 diabetes mellitus"),
                OnsetDate = new DateTime(2021, 6, 15, 0, 0, 0, DateTimeKind.Utc),
                Notes = "Managed with metformin.",
                RecordedByDoctorId = doctor.Id,
                RecordedByName = doctor.Name,
                CreatedAt = created
            }
        };

        await context.MedicalHistory.InsertManyAsync(items);
        logger.LogInformation("Added sample medical history for the demo patient.");
    }
}
