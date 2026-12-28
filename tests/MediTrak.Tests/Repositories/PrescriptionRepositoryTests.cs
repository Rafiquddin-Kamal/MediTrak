using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using MongoDB.Bson;
using NSubstitute;

namespace MediTrack.Tests.Repositories;

[Collection("mongo")]
public sealed class PrescriptionRepositoryTests(MongoFixture fixture)
{
    private readonly string _encounter = ObjectId.GenerateNewId().ToString();
    private readonly string _patient = ObjectId.GenerateNewId().ToString();

    private Prescription New(int version = 1, string? encounter = null) => new()
    {
        Id = ObjectId.GenerateNewId().ToString(), EncounterId = encounter ?? _encounter, Version = version, PatientId = _patient, PatientName = "Pat",
        DoctorId = Sample.DoctorId, DoctorName = "Dr. One", VerificationCode = Prescription.NewVerificationCode(), CreatedAt = Sample.Now.AddMinutes(version),
        Items = [new PrescriptionItem { MedicineId = Sample.ItemId, GenericName = "g", BrandName = "b", Strength = "1", Dosage = "1", Frequency = "1", DurationDays = 1, Quantity = 10 }]
    };

    [Fact]
    public async Task A_visit_gets_only_one_first_version_and_codes_are_unique()
    {
        var repository = new PrescriptionRepository(fixture.Context);
        var first = New();
        Assert.Equal(PrescriptionWriteResult.Saved, await repository.CreateAsync(first));
        Assert.Equal(PrescriptionWriteResult.Conflict, await repository.CreateAsync(New()));

        var sameCode = New(encounter: ObjectId.GenerateNewId().ToString());
        sameCode.VerificationCode = first.VerificationCode;
        Assert.Equal(PrescriptionWriteResult.CodeTaken, await repository.CreateAsync(sameCode));
        Assert.Equal(first.Id, (await repository.GetByCodeAsync(first.VerificationCode))!.Id);
    }

    [Fact]
    public async Task New_version_replaces_the_old_one_which_stays_readable()
    {
        var repository = new PrescriptionRepository(fixture.RequireTransactions());
        var (first, second) = (New(), New(2));
        await repository.CreateAsync(first);
        Assert.Equal(PrescriptionWriteResult.Saved, await repository.AddVersionAsync(first.Id!, second));

        Assert.Equal([2, 1], (await repository.GetVersionsAsync(_encounter)).Select(p => p.Version));
        Assert.Equal(second.Id, (await repository.GetLatestByEncounterAsync(_encounter))!.Id);
        Assert.Equal([second.Id], (await repository.GetLatestByPatientAsync(_patient)).Select(p => p.Id));
        var old = (await repository.GetByIdAsync(first.Id!))!;
        Assert.False(old.IsLatest);
        Assert.Equal((first.VerificationCode, 10), (old.VerificationCode, old.Items[0].Quantity));
        Assert.Equal(PrescriptionWriteResult.Conflict, await repository.AddVersionAsync(first.Id!, New(3)));
    }

    [Fact]
    public async Task Failed_insert_leaves_the_previous_version_as_the_latest()
    {
        var repository = new PrescriptionRepository(fixture.RequireTransactions());
        var first = New();
        await repository.CreateAsync(first);
        var next = New(2);
        next.VerificationCode = first.VerificationCode;
        Assert.Equal(PrescriptionWriteResult.CodeTaken, await repository.AddVersionAsync(first.Id!, next));
        Assert.True((await repository.GetByIdAsync(first.Id!))!.IsLatest);
    }

    [Fact]
    public async Task Simultaneous_edits_create_one_new_version()
    {
        var repository = new PrescriptionRepository(fixture.RequireTransactions());
        var first = New();
        await repository.CreateAsync(first);
        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => repository.AddVersionAsync(first.Id!, New(2))));
        Assert.Single(results, PrescriptionWriteResult.Saved);
        Assert.Equal(2, (await repository.GetVersionsAsync(_encounter)).Count);
    }

    [Fact]
    public async Task Partly_filled_prescription_gets_no_new_version()
    {
        var repository = new PrescriptionRepository(fixture.RequireTransactions());
        var first = New();
        first.DispensedTotal = 1;
        await repository.CreateAsync(first);
        Assert.Equal(PrescriptionWriteResult.Conflict, await repository.AddVersionAsync(first.Id!, New(2)));
    }

    /// <summary>F18 through the real query: a resolved allergy no longer warns.</summary>
    [Fact]
    public async Task Resolved_allergy_is_ignored_by_the_safety_check()
    {
        var history = new MedicalHistoryRepository(fixture.Context);
        var allergy = Sample.Item();
        (allergy.Id, allergy.PatientId) = (null, _patient);
        await history.CreateAsync(allergy);
        var records = new HealthRecordService(Substitute.For<IUserRepository>(), Substitute.For<IEncounterRepository>(), history,
            new DefaultRecordAccessPolicy(), new FixedClock(Sample.Now), new ClinicTime("Asia/Dhaka"));
        var safety = new PrescriptionSafetyService(records, new DrugInteractionRepository(fixture.Context));
        Medicine[] medicines = [new() { Id = Sample.ItemId, GenericName = "Amoxicillin", BrandName = "Moxacil", DrugGroup = "PENICILLIN" }];

        Assert.Single(await safety.CheckAsync(_patient, medicines));
        await history.ResolveAsync(allergy.Id!, "Dr. One", Sample.Now);
        Assert.Empty(await safety.CheckAsync(_patient, medicines));
    }

    [Fact]
    public async Task Seeded_interactions_are_found_only_when_both_medicines_are_listed()
    {
        var repository = new DrugInteractionRepository(fixture.Context);
        Assert.Equal(AlertSeverity.Severe, Assert.Single(await repository.GetAmongAsync(["warfarin", "ibuprofen", "x"])).Severity);
        Assert.Empty(await repository.GetAmongAsync(["warfarin"]));
    }
}
