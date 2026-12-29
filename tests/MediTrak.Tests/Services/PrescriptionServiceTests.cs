using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MediTrack.Tests.Services;

public class PrescriptionServiceTests
{
    private const string PrescriptionId = "64b0000000000000000000f1";
    private const string NapaId = "64b0000000000000000000c1";
    private const string SecloId = "64b0000000000000000000c2";

    private readonly IPrescriptionRepository _prescriptions = Substitute.For<IPrescriptionRepository>();
    private readonly IEncounterRepository _encounters = Substitute.For<IEncounterRepository>();
    private readonly IMedicineRepository _medicines = Substitute.For<IMedicineRepository>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IPrescriptionSafetyService _safety = Substitute.For<IPrescriptionSafetyService>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly Medicine _napa = new() { Id = NapaId, GenericName = "Paracetamol", BrandName = "Napa", Strength = "500 mg" };
    private readonly Medicine _seclo = new() { Id = SecloId, GenericName = "Omeprazole", BrandName = "Seclo", Strength = "20 mg" };
    private readonly PrescriptionService _service;

    public PrescriptionServiceTests()
    {
        _service = new PrescriptionService(_prescriptions, _encounters, _medicines, _users, _safety, new RoleOnlyAccessPolicy(),
            _notifications, new FixedClock(Sample.Now), NullLogger<PrescriptionService>.Instance);
        _encounters.GetByIdAsync(Sample.EncounterId).Returns(Sample.Encounter());
        _users.GetByIdAsync(Sample.PatientId).Returns(Sample.PatientUser());
        _medicines.GetByIdsAsync(default!).ReturnsForAnyArgs([_napa, _seclo]);
        _safety.CheckAsync(default!, default!).ReturnsForAnyArgs([]);
        _prescriptions.CreateAsync(default!).ReturnsForAnyArgs(PrescriptionWriteResult.Saved);
        _prescriptions.AddVersionAsync(default!, default!).ReturnsForAnyArgs(PrescriptionWriteResult.Saved);
        _prescriptions.GetVersionsAsync(default!).ReturnsForAnyArgs([]);
    }

    private static PrescriptionItemInput Item(string medicine = NapaId, int quantity = 10, int days = 5, string dosage = " 1 tablet ", string frequency = "1+0+1") =>
        new(medicine, dosage, frequency, days, quantity, " ");

    private Prescription Store(bool latest = true, int dispensed = 0)
    {
        var p = new Prescription
        {
            Id = PrescriptionId, EncounterId = Sample.EncounterId, PatientId = Sample.PatientId, DoctorId = Sample.DoctorId, DoctorName = "Dr. One",
            IsLatest = latest, DispensedTotal = dispensed, VerificationCode = "OLD", Items = [new PrescriptionItem { MedicineId = NapaId, Quantity = 10, Dispensed = dispensed }]
        };
        _prescriptions.GetByIdAsync(PrescriptionId).Returns(p);
        return p;
    }

    private Task<PharmacyResult<PrescriptionSave>> Create(RecordActor? actor = null, string[]? acknowledged = null, params PrescriptionItemInput[] items) =>
        _service.CreateAsync(actor ?? Sample.Doctor, Sample.EncounterId, items, acknowledged ?? []);

    private async Task AssertNothingSaved()
    {
        await _prescriptions.DidNotReceiveWithAnyArgs().CreateAsync(default!);
        await _prescriptions.DidNotReceiveWithAnyArgs().AddVersionAsync(default!, default!);
    }

    /// <summary>F12: revoking access also stops the treating doctor, whose form and safety alerts show clinical data.</summary>
    [Fact]
    public async Task Treating_doctor_without_record_access_can_neither_write_nor_edit()
    {
        var access = Substitute.For<IRecordAccessPolicy>();   // refuses everybody
        var service = new PrescriptionService(_prescriptions, _encounters, _medicines, _users, _safety, access,
            _notifications, new FixedClock(Sample.Now), NullLogger<PrescriptionService>.Instance);
        Store();
        Assert.Equal(PharmacyOutcome.AccessDenied, (await service.GetNewDraftAsync(Sample.Doctor, Sample.EncounterId)).Outcome);
        Assert.Equal(PharmacyOutcome.AccessDenied, (await service.GetEditDraftAsync(Sample.Doctor, PrescriptionId)).Outcome);
        Assert.Equal(PharmacyOutcome.AccessDenied, (await service.CreateAsync(Sample.Doctor, Sample.EncounterId, [Item()], [])).Outcome);
        Assert.Equal(PharmacyOutcome.AccessDenied, (await service.EditAsync(Sample.Doctor, PrescriptionId, [Item()], [])).Outcome);
        await _safety.DidNotReceiveWithAnyArgs().CheckAsync(default!, default!);
        await AssertNothingSaved();
    }

    // ---------------------------------------------------------------- F17: writing

    [Fact]
    public async Task Create_saves_version_1_with_a_random_code_and_tells_the_patient()
    {
        var saved = (await Create(items: Item())).Value!.Prescription!;
        Assert.Equal((1, true, Sample.PatientId, "Pat One", Sample.DoctorId, Sample.Now),
            (saved.Version, saved.IsLatest, saved.PatientId, saved.PatientName, saved.DoctorId, saved.CreatedAt));
        Assert.Equal(("Napa", "1 tablet", 10, null, 0),
            (saved.Items[0].BrandName, saved.Items[0].Dosage, saved.Items[0].Quantity, saved.Items[0].Instructions, saved.Items[0].Dispensed));
        Assert.Matches("^[2-9A-Z]{5}-[2-9A-Z]{5}$", saved.VerificationCode);
        // The code must not be in the notification: it is what the pharmacist checks.
        await _notifications.Received(1).SendAsync(Sample.PatientId, NotificationCategory.Prescription, Arg.Any<string>(),
            Arg.Is<string>(m => !m.Contains(saved.VerificationCode)), $"/Prescription/Details/{saved.Id}");
    }

    [Fact]
    public async Task Prescription_without_items_is_refused()
    {
        Assert.Equal(PharmacyOutcome.Invalid, (await Create()).Outcome);
        await AssertNothingSaved();
    }

    public static TheoryData<PrescriptionItemInput> BadItems =>
    [
        Item(quantity: 0), Item(quantity: -1), Item(quantity: 1001), Item(days: 0), Item(days: 366), Item(dosage: " "),
        Item(frequency: ""), Item(medicine: "bad-id"), Item(medicine: Sample.UnknownId), Item(dosage: new string('x', 101))
    ];

    [Theory, MemberData(nameof(BadItems))]
    public async Task Bad_item_is_refused(PrescriptionItemInput item)
    {
        Assert.Equal(PharmacyOutcome.Invalid, (await Create(items: item)).Outcome);
        await AssertNothingSaved();
    }

    [Fact]
    public async Task Same_medicine_twice_or_a_discontinued_one_is_refused()
    {
        Assert.Equal(PharmacyOutcome.Invalid, (await Create(items: [Item(), Item()])).Outcome);
        _napa.IsActive = false;
        Assert.Equal(PharmacyOutcome.Invalid, (await Create(items: Item())).Outcome);
        await AssertNothingSaved();
    }

    [Fact]
    public async Task Only_the_treating_doctor_can_prescribe()
    {
        foreach (var actor in new[] { Sample.OtherDoctor, Sample.Patient, Sample.ActorWith(Role.Pharmacist), Sample.ActorWith(Role.Admin) })
            Assert.Equal(PharmacyOutcome.AccessDenied, (await Create(actor, items: Item())).Outcome);
        Assert.Equal(PharmacyOutcome.NotFound, (await _service.CreateAsync(Sample.Doctor, Sample.UnknownId, [Item()], [])).Outcome);
        Assert.Equal(PharmacyOutcome.NotFound, (await _service.CreateAsync(Sample.Doctor, "bad-id", [Item()], [])).Outcome);
        await AssertNothingSaved();
    }

    [Fact]
    public async Task Visit_with_a_prescription_cannot_get_a_second_one()
    {
        _prescriptions.CreateAsync(default!).ReturnsForAnyArgs(PrescriptionWriteResult.Conflict);
        Assert.Equal(PharmacyOutcome.Duplicate, (await Create(items: Item())).Outcome);
    }

    [Fact]
    public async Task A_used_code_is_replaced_by_another_one()
    {
        var codes = new List<string>();
        _prescriptions.CreateAsync(Arg.Do<Prescription>(p => codes.Add(p.VerificationCode)))
            .Returns(PrescriptionWriteResult.CodeTaken, PrescriptionWriteResult.Saved);
        Assert.True((await Create(items: Item())).Succeeded);
        Assert.Equal(2, codes.Distinct().Count());
    }

    [Fact]
    public async Task Failed_notification_does_not_undo_the_prescription()
    {
        _notifications.SendAsync(default!, default, default!, default!, default).ThrowsAsyncForAnyArgs(new InvalidOperationException());
        Assert.True((await Create(items: Item())).Succeeded);
    }

    // ---------------------------------------------------------------- F17: editing

    [Fact]
    public async Task Edit_adds_a_version_with_a_new_code_and_leaves_the_old_one_alone()
    {
        var old = Store();
        var saved = (await _service.EditAsync(Sample.Doctor, PrescriptionId, [Item(quantity: 20)], [])).Value!.Prescription!;
        Assert.Equal((2, 20), (saved.Version, saved.Items[0].Quantity));
        Assert.NotEqual(old.Id, saved.Id);
        Assert.NotEqual(old.VerificationCode, saved.VerificationCode);
        Assert.Equal((1, 10), (old.Version, old.Items[0].Quantity));
        await _prescriptions.Received(1).AddVersionAsync(PrescriptionId, saved);
    }

    [Theory]
    [InlineData(false, 0), InlineData(true, 1)]
    public async Task Old_or_partly_filled_version_is_read_only(bool latest, int dispensed)
    {
        Store(latest, dispensed);
        Assert.Equal(PharmacyOutcome.Changed, (await _service.EditAsync(Sample.Doctor, PrescriptionId, [Item()], [])).Outcome);
        Assert.Equal(PharmacyOutcome.Changed, (await _service.GetEditDraftAsync(Sample.Doctor, PrescriptionId)).Outcome);
        await AssertNothingSaved();
    }

    [Fact]
    public async Task Another_doctor_cannot_edit()
    {
        Store();
        Assert.Equal(PharmacyOutcome.AccessDenied, (await _service.EditAsync(Sample.OtherDoctor, PrescriptionId, [Item()], [])).Outcome);
        await AssertNothingSaved();
    }

    [Theory]
    [InlineData(PrescriptionWriteResult.Conflict, PharmacyOutcome.Changed)]
    [InlineData(PrescriptionWriteResult.TransactionsUnsupported, PharmacyOutcome.DatabaseUnavailable)]
    public async Task Edit_that_loses_a_race_is_reported(PrescriptionWriteResult written, PharmacyOutcome expected)
    {
        Store();
        _prescriptions.AddVersionAsync(default!, default!).ReturnsForAnyArgs(written);
        Assert.Equal(expected, (await _service.EditAsync(Sample.Doctor, PrescriptionId, [Item()], [])).Outcome);
        await _notifications.DidNotReceiveWithAnyArgs().SendAsync(default!, default, default!, default!);
    }

    // ---------------------------------------------------------------- F18: acknowledging

    private static InteractionAlert Alert(string key) => new() { Key = key, Message = "m", Severity = AlertSeverity.Severe };

    [Fact]
    public async Task Save_is_refused_until_every_alert_is_acknowledged()
    {
        _safety.CheckAsync(default!, default!).ReturnsForAnyArgs([Alert("a"), Alert("b")]);
        foreach (var ticked in new string[][] { [], ["a"], ["a", "other"] })
        {
            var refused = await Create(acknowledged: ticked, items: Item());
            Assert.Equal(PharmacyOutcome.NeedsAcknowledgement, refused.Outcome);
            Assert.Equal(["a", "b"], refused.Value!.Alerts.Select(x => x.Key));
        }
        await AssertNothingSaved();
    }

    [Fact]
    public async Task Acknowledged_alerts_are_stored_with_the_doctor_and_time()
    {
        _safety.CheckAsync(default!, default!).ReturnsForAnyArgs([Alert("a")]);
        var alert = Assert.Single((await Create(acknowledged: ["a"], items: Item())).Value!.Prescription!.Alerts);
        Assert.Equal((Sample.DoctorId, "Dr. One", (DateTime?)Sample.Now), (alert.AcknowledgedByDoctorId, alert.AcknowledgedByName, alert.AcknowledgedAt));
    }

    [Fact]
    public async Task Edit_runs_the_check_again()
    {
        Store();
        _safety.CheckAsync(default!, default!).ReturnsForAnyArgs([Alert("new")]);
        Assert.Equal(PharmacyOutcome.NeedsAcknowledgement, (await _service.EditAsync(Sample.Doctor, PrescriptionId, [Item(SecloId)], ["old"])).Outcome);
        await _safety.Received(1).CheckAsync(Sample.PatientId, Arg.Is<IReadOnlyList<Medicine>>(m => m.Single() == _seclo));
        await AssertNothingSaved();
    }

    // ---------------------------------------------------------------- reading

    [Fact]
    public async Task Patients_see_only_their_own_and_other_roles_nothing()
    {
        Store();
        Assert.True((await _service.GetAsync(Sample.Patient, PrescriptionId)).Succeeded);
        Assert.True((await _service.GetAsync(Sample.Doctor, PrescriptionId)).Succeeded);
        foreach (var actor in new[] { Sample.Patient with { Id = Sample.OtherPatientId }, Sample.ActorWith(Role.Pharmacist), Sample.ActorWith(Role.Admin) })
        {
            Assert.Equal(PharmacyOutcome.AccessDenied, (await _service.GetAsync(actor, PrescriptionId)).Outcome);
            Assert.Equal(PharmacyOutcome.AccessDenied, (await _service.GetForVisitAsync(actor, Sample.EncounterId)).Outcome);
        }
        Assert.Equal(PharmacyOutcome.AccessDenied, (await _service.GetMineAsync(Sample.Doctor)).Outcome);
        Assert.Equal(PharmacyOutcome.NotFound, (await _service.GetAsync(Sample.Doctor, "bad-id")).Outcome);
    }
}
