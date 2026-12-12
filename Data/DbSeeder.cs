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

        await MongoConnectionCheck.VerifyAsync(context, logger);
        await CreateIndexesAsync(context);
        await RemoveLegacyPatientProfileIndexAsync(context, logger);

        if (!isDevelopment) return;

        var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
        var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();
        await SeedUsersAsync(config, auth, logger);
        await SeedDirectoryAsync(context, clock, logger);
        await SeedProfilesAsync(context, clock, logger);
        await SeedSampleHistoryAsync(context, clock, logger);
    }

    private static async Task CreateIndexesAsync(MongoDbContext context)
    {
        await context.Users.Indexes.CreateOneAsync(new CreateIndexModel<User>(
            Builders<User>.IndexKeys.Ascending(u => u.Email),
            new CreateIndexOptions { Unique = true, Name = "ux_users_email" }));

        await context.Encounters.Indexes.CreateManyAsync(new[]
        {
            new CreateIndexModel<Encounter>(
                Builders<Encounter>.IndexKeys.Ascending(e => e.PatientId).Descending(e => e.VisitDate),
                new CreateIndexOptions { Name = "ix_encounters_patient_visitDate" }),
            new CreateIndexModel<Encounter>(
                Builders<Encounter>.IndexKeys.Ascending(e => e.DoctorId).Descending(e => e.CreatedAt),
                new CreateIndexOptions { Name = "ix_encounters_doctor_createdAt" })
        });

        await context.MedicalHistory.Indexes.CreateManyAsync(new[]
        {
            new CreateIndexModel<MedicalHistoryItem>(
                Builders<MedicalHistoryItem>.IndexKeys.Ascending(h => h.PatientId).Ascending(h => h.Type).Ascending(h => h.Status),
                new CreateIndexOptions { Name = "ix_history_patient_type_status" }),
            new CreateIndexModel<MedicalHistoryItem>(
                Builders<MedicalHistoryItem>.IndexKeys.Ascending(h => h.PatientId).Ascending(h => h.Type).Ascending(h => h.NormalizedDescription),
                new CreateIndexOptions<MedicalHistoryItem>
                {
                    Name = "ux_history_active_entry",
                    Unique = true,
                    PartialFilterExpression = Builders<MedicalHistoryItem>.Filter.Eq(h => h.Status, HistoryItemStatus.Active)
                })
        });

        await context.Hospitals.Indexes.CreateOneAsync(new CreateIndexModel<Hospital>(
            Builders<Hospital>.IndexKeys.Ascending(h => h.Name),
            new CreateIndexOptions { Unique = true, Name = "ux_hospitals_name" }));
        await context.Departments.Indexes.CreateOneAsync(new CreateIndexModel<Department>(
            Builders<Department>.IndexKeys.Ascending(d => d.HospitalId).Ascending(d => d.Code),
            new CreateIndexOptions { Unique = true, Name = "ux_departments_hospital_code" }));
        await context.Pharmacies.Indexes.CreateOneAsync(new CreateIndexModel<Pharmacy>(
            Builders<Pharmacy>.IndexKeys.Ascending(p => p.Name),
            new CreateIndexOptions { Unique = true, Name = "ux_pharmacies_name" }));
        await context.DoctorProfiles.Indexes.CreateOneAsync(new CreateIndexModel<DoctorProfile>(
            Builders<DoctorProfile>.IndexKeys.Ascending(p => p.LicenceNumber),
            new CreateIndexOptions { Unique = true, Name = "ux_doctorProfiles_licence" }));
        await context.Notifications.Indexes.CreateManyAsync(new[]
        {
            new CreateIndexModel<Notification>(
                Builders<Notification>.IndexKeys.Ascending(n => n.RecipientUserId).Descending(n => n.CreatedAt),
                new CreateIndexOptions { Name = "ix_notifications_recipient_createdAt" }),
            new CreateIndexModel<Notification>(
                Builders<Notification>.IndexKeys.Ascending(n => n.RecipientUserId).Ascending(n => n.IsRead).Descending(n => n.CreatedAt),
                new CreateIndexOptions { Name = "ix_notifications_recipient_unread" })
        });

        await context.AvailabilityTemplates.Indexes.CreateManyAsync(new[]
        {
            new CreateIndexModel<AvailabilityTemplate>(
                Builders<AvailabilityTemplate>.IndexKeys
                    .Ascending(t => t.DoctorId).Ascending(t => t.HospitalId).Ascending(t => t.DayOfWeek),
                new CreateIndexOptions { Name = "ix_availabilityTemplates_doctor_hospital_day" }),
            new CreateIndexModel<AvailabilityTemplate>(
                Builders<AvailabilityTemplate>.IndexKeys
                    .Ascending(t => t.DoctorId).Ascending(t => t.IsActive),
                new CreateIndexOptions { Name = "ix_availabilityTemplates_doctor_active" })
        });

        await context.Slots.Indexes.CreateManyAsync(new[]
        {
            new CreateIndexModel<Slot>(
                Builders<Slot>.IndexKeys.Ascending(s => s.DoctorId).Ascending(s => s.StartUtc),
                new CreateIndexOptions { Unique = true, Name = "ux_slots_doctor_startUtc" }),
            new CreateIndexModel<Slot>(
                Builders<Slot>.IndexKeys.Ascending(s => s.HospitalId).Ascending(s => s.StartUtc),
                new CreateIndexOptions { Name = "ix_slots_hospital_startUtc" }),
            new CreateIndexModel<Slot>(
                Builders<Slot>.IndexKeys.Ascending(s => s.DoctorId).Ascending(s => s.Status).Ascending(s => s.StartUtc),
                new CreateIndexOptions { Name = "ix_slots_doctor_status_startUtc" })
        });
    }

    /// <summary>
    /// Older versions stored a separate userId field on patientProfiles. The current
    /// model intentionally uses the patient's user ID as MongoDB _id, so the old
    /// unique index on userId (which is null in current documents) must be removed.
    /// </summary>
    private static async Task RemoveLegacyPatientProfileIndexAsync(MongoDbContext context, ILogger logger)
    {
        using var cursor = await context.PatientProfiles.Indexes.ListAsync();
        var indexes = await cursor.ToListAsync();
        var hasLegacyIndex = indexes.Any(index =>
            index.TryGetValue("name", out var name) && name.IsString &&
            name.AsString == "ux_patient_profiles_userId");

        if (!hasLegacyIndex) return;

        await context.PatientProfiles.Indexes.DropOneAsync("ux_patient_profiles_userId");
        logger.LogInformation("Removed obsolete patient profile userId index; patient profiles now use _id as the user link.");
    }

    private static async Task SeedUsersAsync(IConfiguration config, IAuthService auth, ILogger logger)
    {
        var seeds = config.GetSection("SeedUsers").GetChildren().ToList();
        var legacy = config.GetSection("SeedUser");
        if (legacy.Exists()) seeds.Add(legacy);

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

    private static async Task SeedDirectoryAsync(MongoDbContext context, TimeProvider clock, ILogger logger)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var hospitalFilter = Builders<Hospital>.Filter.Eq(h => h.Name, "MediTrak Demo Hospital");
        var hospitalUpdate = Builders<Hospital>.Update
            .SetOnInsert(h => h.Name, "MediTrak Demo Hospital")
            .SetOnInsert(h => h.Address, "Dhanmondi, Dhaka, Bangladesh")
            .SetOnInsert(h => h.Phone, "+880 2 0000 0000")
            .SetOnInsert(h => h.IsActive, true)
            .SetOnInsert(h => h.CreatedAt, now);
        var hospital = await context.Hospitals.FindOneAndUpdateAsync(
            hospitalFilter, hospitalUpdate,
            new FindOneAndUpdateOptions<Hospital> { IsUpsert = true, ReturnDocument = ReturnDocument.After });

        var departments = new[]
        {
            (Name: "General Medicine", Code: "GEN", Description: "General adult medical care."),
            (Name: "Cardiology", Code: "CARD", Description: "Heart and cardiovascular care."),
            (Name: "Orthopedics", Code: "ORTH", Description: "Bone, joint and musculoskeletal care.")
        };
        foreach (var item in departments)
        {
            var filter = Builders<Department>.Filter.Eq(d => d.HospitalId, hospital.Id!) &
                         Builders<Department>.Filter.Eq(d => d.Code, item.Code);
            var update = Builders<Department>.Update
                .SetOnInsert(d => d.HospitalId, hospital.Id!)
                .SetOnInsert(d => d.Name, item.Name)
                .SetOnInsert(d => d.Code, item.Code)
                .SetOnInsert(d => d.Description, item.Description)
                .SetOnInsert(d => d.IsActive, true)
                .SetOnInsert(d => d.CreatedAt, now);
            await context.Departments.UpdateOneAsync(filter, update, new UpdateOptions { IsUpsert = true });
        }

        var pharmacyFilter = Builders<Pharmacy>.Filter.Eq(p => p.Name, "MediTrak Demo Pharmacy");
        var pharmacyUpdate = Builders<Pharmacy>.Update
            .SetOnInsert(p => p.Name, "MediTrak Demo Pharmacy")
            .SetOnInsert(p => p.Address, "Dhanmondi, Dhaka, Bangladesh")
            .SetOnInsert(p => p.Phone, "+880 2 0000 0001")
            .SetOnInsert(p => p.IsActive, true)
            .SetOnInsert(p => p.CreatedAt, now);
        await context.Pharmacies.UpdateOneAsync(pharmacyFilter, pharmacyUpdate, new UpdateOptions { IsUpsert = true });
        logger.LogInformation("Verified demo hospital, departments and pharmacy seed data.");
    }

    private static async Task SeedProfilesAsync(MongoDbContext context, TimeProvider clock, ILogger logger)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var users = await context.Users.Find(u => u.IsActive).ToListAsync();
        foreach (var user in users.Where(u => u.Id != null && u.Role == Role.Patient))
        {
            var filter = Builders<PatientProfile>.Filter.Eq(p => p.Id, user.Id);
            var update = Builders<PatientProfile>.Update.SetOnInsert(p => p.CreatedAt, now);
            await context.PatientProfiles.UpdateOneAsync(filter, update, new UpdateOptions { IsUpsert = true });
        }

        var generalMedicine = await context.Departments
            .Find(d => d.Code == "GEN").FirstOrDefaultAsync();
        foreach (var user in users.Where(u => u.Id != null && u.Role == Role.Doctor))
        {
            var filter = Builders<DoctorProfile>.Filter.Eq(p => p.Id, user.Id);
            var update = Builders<DoctorProfile>.Update
                .SetOnInsert(p => p.Specialty, "General Medicine")
                .SetOnInsert(p => p.DepartmentId, generalMedicine?.Id)
                .SetOnInsert(p => p.ConsultationFee, 1000m)
                .SetOnInsert(p => p.LicenceNumber, $"DEMO-{user.Id}")
                .SetOnInsert(p => p.VerificationStatus, DoctorVerificationStatus.Approved)
                .SetOnInsert(p => p.RatingAverage, 0d)
                .SetOnInsert(p => p.RatingCount, 0)
                .SetOnInsert(p => p.CreatedAt, now);
            await context.DoctorProfiles.UpdateOneAsync(filter, update, new UpdateOptions { IsUpsert = true });
        }
        logger.LogInformation("Verified patient and doctor profiles for active demo users.");
    }

    /// <summary>Gives the demo patient sample history so the F8 pages are not empty.</summary>
    private static async Task SeedSampleHistoryAsync(MongoDbContext context, TimeProvider clock, ILogger logger)
    {
        var patient = await context.Users.Find(u => u.Email == "patient@meditrack.local").FirstOrDefaultAsync();
        var doctor = await context.Users.Find(u => u.Email == "doctor@meditrack.local").FirstOrDefaultAsync();
        if (patient?.Id is null || doctor?.Id is null) return;
        if (await context.MedicalHistory.Find(h => h.PatientId == patient.Id).AnyAsync()) return;

        var created = clock.GetUtcNow().UtcDateTime.AddDays(-2);
        var items = new[]
        {
            new MedicalHistoryItem
            {
                PatientId = patient.Id, Type = HistoryItemType.Allergy,
                Description = "Penicillin", NormalizedDescription = MedicalHistoryItem.Normalize("Penicillin"),
                Severity = AllergySeverity.Severe, Reaction = "Hives and swelling",
                OnsetDate = new DateTime(2019, 3, 1, 0, 0, 0, DateTimeKind.Utc),
                RecordedByDoctorId = doctor.Id, RecordedByName = doctor.Name, CreatedAt = created
            },
            new MedicalHistoryItem
            {
                PatientId = patient.Id, Type = HistoryItemType.ChronicCondition,
                Description = "Type 2 diabetes mellitus",
                NormalizedDescription = MedicalHistoryItem.Normalize("Type 2 diabetes mellitus"),
                OnsetDate = new DateTime(2021, 6, 15, 0, 0, 0, DateTimeKind.Utc),
                Notes = "Managed with metformin.",
                RecordedByDoctorId = doctor.Id, RecordedByName = doctor.Name, CreatedAt = created
            }
        };
        await context.MedicalHistory.InsertManyAsync(items);
        logger.LogInformation("Added sample medical history for the demo patient.");
    }
}
