using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace MediTrack.Tests.Repositories;

// Every test uses newly generated patient ids, so tests cannot see each other's documents.

[Collection("mongo")]
public class EncounterRepositoryTests(MongoFixture mongo)
{
    private readonly EncounterRepository _repo = new(mongo.Context);

    private async Task<Encounter> Stored(string? patientId = null, DateTime? visitDate = null)
    {
        var e = Sample.Encounter();
        e.Id = null;
        e.PatientId = patientId ?? ObjectId.GenerateNewId().ToString();
        e.VisitDate = visitDate ?? e.VisitDate;
        e.Vitals = new VitalSigns { PulseBpm = 70 };
        await _repo.CreateAsync(e);
        return e;
    }

    [Fact]
    public async Task CreateAsync_then_GetByIdAsync_round_trips()
    {
        var e = await Stored();
        var read = await _repo.GetByIdAsync(e.Id!);
        Assert.Equivalent(e, read);
        Assert.Equal(DateTimeKind.Utc, read!.CreatedAt.Kind);
    }

    [Fact]
    public async Task GetByIdAsync_unknown_is_null() => Assert.Null(await _repo.GetByIdAsync(ObjectId.GenerateNewId().ToString()));

    [Fact]
    public async Task GetByPatientAsync_returns_only_that_patient_newest_first()
    {
        var older = await Stored(visitDate: Sample.Now.AddDays(-5));
        var newer = await Stored(older.PatientId, Sample.Now);
        await Stored();
        Assert.Equal([newer.Id, older.Id], (await _repo.GetByPatientAsync(older.PatientId)).Select(e => e.Id));
    }

    [Fact]
    public async Task UpdateClinicalFieldsAsync_saves_for_the_author_inside_the_window()
    {
        var e = await Stored();
        e.Notes = "changed";
        e.PatientId = ObjectId.GenerateNewId().ToString(); // not a clinical field: must not be saved
        Assert.True(await _repo.UpdateClinicalFieldsAsync(e, Sample.DoctorId, e.CreatedAt.AddSeconds(-1)));
        var read = await _repo.GetByIdAsync(e.Id!);
        Assert.Equal("changed", read!.Notes);
        Assert.NotEqual(e.PatientId, read.PatientId);
    }

    [Theory]
    [InlineData(Sample.OtherDoctorId, -1), InlineData(Sample.DoctorId, 0)]
    public async Task UpdateClinicalFieldsAsync_refuses_other_doctors_and_closed_windows(string doctorId, int cutoffSeconds)
    {
        var e = await Stored();
        e.Notes = "changed";
        Assert.False(await _repo.UpdateClinicalFieldsAsync(e, doctorId, e.CreatedAt.AddSeconds(cutoffSeconds)));
        Assert.Equal("Dry cough", (await _repo.GetByIdAsync(e.Id!))!.Notes);
    }
}

[Collection("mongo")]
public class MedicalHistoryRepositoryTests(MongoFixture mongo)
{
    private readonly MedicalHistoryRepository _repo = new(mongo.Context);

    private static MedicalHistoryItem New(string? patientId = null, string description = "Penicillin", HistoryItemType type = HistoryItemType.Allergy)
    {
        var item = Sample.Item(type, description);
        item.Id = null;
        item.PatientId = patientId ?? ObjectId.GenerateNewId().ToString();
        return item;
    }

    private async Task<MedicalHistoryItem> Stored(string? patientId = null, string description = "Penicillin", HistoryItemType type = HistoryItemType.Allergy)
    {
        var item = New(patientId, description, type);
        Assert.True(await _repo.CreateAsync(item));
        return item;
    }

    [Fact]
    public async Task CreateAsync_then_GetByIdAsync_round_trips()
    {
        var item = await Stored();
        Assert.Equivalent(item, await _repo.GetByIdAsync(item.Id!));
    }

    [Fact]
    public async Task GetByIdAsync_unknown_is_null() => Assert.Null(await _repo.GetByIdAsync(ObjectId.GenerateNewId().ToString()));

    [Fact]
    public async Task CreateAsync_refuses_an_active_duplicate_but_allows_it_once_resolved()
    {
        var first = await Stored();
        Assert.False(await _repo.CreateAsync(New(first.PatientId)));
        Assert.True(await _repo.ResolveAsync(first.Id!, "Dr. Two", Sample.Now));
        Assert.True(await _repo.CreateAsync(New(first.PatientId)));
    }

    [Fact]
    public async Task GetByPatientAsync_returns_only_that_patient_newest_first()
    {
        var older = New(); older.CreatedAt = Sample.Now.AddDays(-3);
        await _repo.CreateAsync(older);
        var newer = await Stored(older.PatientId, "Dust");
        await Stored();
        Assert.Equal([newer.Id, older.Id], (await _repo.GetByPatientAsync(older.PatientId)).Select(h => h.Id));
    }

    [Fact]
    public async Task GetActiveAllergiesAsync_skips_resolved_and_other_types()
    {
        var active = await Stored();
        var resolved = await Stored(active.PatientId, "Egg");
        await _repo.ResolveAsync(resolved.Id!, "Dr", Sample.Now);
        await Stored(active.PatientId, "Asthma", HistoryItemType.ChronicCondition);
        Assert.Equal(active.Id, Assert.Single(await _repo.GetActiveAllergiesAsync(active.PatientId)).Id);
    }

    [Fact]
    public async Task ActiveDuplicateExistsAsync_matches_patient_type_and_description()
    {
        var item = await Stored();
        Assert.True(await _repo.ActiveDuplicateExistsAsync(item.PatientId, HistoryItemType.Allergy, "penicillin"));
        Assert.False(await _repo.ActiveDuplicateExistsAsync(item.PatientId, HistoryItemType.Allergy, "penicillin", item.Id));
        Assert.False(await _repo.ActiveDuplicateExistsAsync(item.PatientId, HistoryItemType.Surgery, "penicillin"));
        Assert.False(await _repo.ActiveDuplicateExistsAsync(ObjectId.GenerateNewId().ToString(), HistoryItemType.Allergy, "penicillin"));
        await _repo.ResolveAsync(item.Id!, "Dr", Sample.Now);
        Assert.False(await _repo.ActiveDuplicateExistsAsync(item.PatientId, HistoryItemType.Allergy, "penicillin"));
    }

    [Fact]
    public async Task UpdateDetailsAsync_saves_for_the_author_inside_the_window()
    {
        var item = await Stored();
        item.Reaction = "Hives";
        Assert.True(await _repo.UpdateDetailsAsync(item, Sample.DoctorId, item.CreatedAt.AddSeconds(-1)));
        Assert.Equal("Hives", (await _repo.GetByIdAsync(item.Id!))!.Reaction);
    }

    [Theory]
    [InlineData("other doctor"), InlineData("window closed"), InlineData("resolved"), InlineData("duplicate")]
    public async Task UpdateDetailsAsync_refuses(string reason)
    {
        var item = await Stored();
        if (reason == "resolved") await _repo.ResolveAsync(item.Id!, "Dr", Sample.Now);
        if (reason == "duplicate")
        {
            await Stored(item.PatientId, "Dust");
            (item.Description, item.NormalizedDescription) = ("Dust", "dust");
        }
        Assert.False(await _repo.UpdateDetailsAsync(item,
            reason == "other doctor" ? Sample.OtherDoctorId : Sample.DoctorId,
            reason == "window closed" ? item.CreatedAt : item.CreatedAt.AddSeconds(-1)));
    }

    [Fact]
    public async Task ResolveAsync_works_once()
    {
        var item = await Stored();
        Assert.True(await _repo.ResolveAsync(item.Id!, "Dr. Two", Sample.Now));
        Assert.False(await _repo.ResolveAsync(item.Id!, "Dr. Three", Sample.Now));
        var read = (await _repo.GetByIdAsync(item.Id!))!;
        Assert.Equal((HistoryItemStatus.Resolved, "Dr. Two", Sample.Now), (read.Status, read.ResolvedByName, read.ResolvedAt));
    }
}

[Collection("mongo")]
public class UserRepositoryTests(MongoFixture mongo)
{
    private readonly UserRepository _repo = new(mongo.Context);

    private async Task<User> Stored(string name, Role role = Role.Patient, bool active = true)
    {
        var user = new User { Name = name, Email = Guid.NewGuid().ToString("N") + "@test.local", Role = role, IsActive = active };
        await _repo.CreateAsync(user);
        return user;
    }

    [Fact]
    public async Task GetByIdAsync_finds_the_user()
    {
        var user = await Stored("Find Me");
        Assert.Equal(user.Email, (await _repo.GetByIdAsync(user.Id!))!.Email);
        Assert.Null(await _repo.GetByIdAsync(ObjectId.GenerateNewId().ToString()));
    }

    [Fact]
    public async Task SearchByRoleAsync_matches_name_or_email_for_active_users_of_that_role()
    {
        var tag = Guid.NewGuid().ToString("N");
        var patient = await Stored("Zed " + tag);
        await Stored("Doc " + tag, Role.Doctor);
        await Stored("Gone " + tag, active: false);
        Assert.Equal(patient.Id, Assert.Single(await _repo.SearchByRoleAsync(Role.Patient, "zed " + tag.ToUpperInvariant(), 25)).Id);
        Assert.Equal(patient.Id, Assert.Single(await _repo.SearchByRoleAsync(Role.Patient, tag, 25)).Id);
        Assert.Equal(patient.Id, Assert.Single(await _repo.SearchByRoleAsync(Role.Patient, patient.Email, 25)).Id);
    }

    [Fact]
    public async Task SearchByRoleAsync_treats_special_characters_literally()
    {
        var tag = Guid.NewGuid().ToString("N");
        await Stored("A" + tag);
        Assert.Empty(await _repo.SearchByRoleAsync(Role.Patient, "." + tag, 25));
    }

    [Fact]
    public async Task SearchByRoleAsync_sorts_by_name_and_applies_the_limit()
    {
        var tag = Guid.NewGuid().ToString("N");
        foreach (var n in new[] { "C", "A", "B" }) await Stored(tag + n);
        Assert.Equal([tag + "A", tag + "B"], (await _repo.SearchByRoleAsync(Role.Patient, tag, 2)).Select(u => u.Name));
    }
}
