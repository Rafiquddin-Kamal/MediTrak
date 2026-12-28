using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using NSubstitute;

namespace MediTrack.Tests.Services;

public class MedicineCatalogServiceTests
{
    private static readonly MedicineInput Napa = new(" Paracetamol ", " Napa  Extra ", " 500 MG ", MedicineForm.Tablet);

    private readonly IMedicineRepository _medicines = Substitute.For<IMedicineRepository>();
    private readonly MedicineCatalogService _service;

    public MedicineCatalogServiceTests()
    {
        _service = new MedicineCatalogService(_medicines, new FixedClock(Sample.Now));
        _medicines.CreateAsync(default!).ReturnsForAnyArgs(true);
        _medicines.UpdateDetailsAsync(default!).ReturnsForAnyArgs(true);
        _medicines.SetActiveAsync(default!, default, default).ReturnsForAnyArgs(true);
        _medicines.SearchAsync(default, default).ReturnsForAnyArgs([]);
        _medicines.GetByIdAsync(Sample.ItemId).Returns(new Medicine { Id = Sample.ItemId, BrandName = "Ace" });
    }

    [Theory]
    [InlineData(Role.Patient), InlineData(Role.Doctor), InlineData(Role.Receptionist)]
    public async Task Other_roles_cannot_use_the_catalog(Role role)
    {
        var actor = Sample.ActorWith(role);
        Assert.Equal(PharmacyOutcome.AccessDenied, (await _service.SearchAsync(actor, null)).Outcome);
        Assert.Equal(PharmacyOutcome.AccessDenied, (await _service.GetAsync(actor, Sample.ItemId)).Outcome);
        Assert.Equal(PharmacyOutcome.AccessDenied, (await _service.AddAsync(actor, Napa)).Outcome);
        await _medicines.DidNotReceiveWithAnyArgs().CreateAsync(default!);
    }

    [Theory]
    [InlineData(Role.Pharmacist, false), InlineData(Role.Admin, true)]
    public async Task Only_admins_see_discontinued_medicines(Role role, bool includeInactive)
    {
        Assert.True((await _service.SearchAsync(Sample.ActorWith(role), "napa")).Succeeded);
        await _medicines.Received(1).SearchAsync("napa", includeInactive);
    }

    [Theory]
    [InlineData(Role.Pharmacist), InlineData(Role.Admin)]
    public async Task Add_saves_trimmed_text_and_normalized_copies(Role role)
    {
        var medicine = (await _service.AddAsync(Sample.ActorWith(role), Napa)).Value!;
        Assert.Equal(("Paracetamol", "Napa  Extra", "500 MG"), (medicine.GenericName, medicine.BrandName, medicine.Strength));
        Assert.Equal(("paracetamol", "napa extra", "500mg"), (medicine.NormalizedGenericName, medicine.NormalizedBrandName, medicine.NormalizedStrength));
        Assert.True(medicine.IsActive);
        Assert.Equal(Sample.Now, medicine.CreatedAt);
        await _medicines.Received(1).CreateAsync(medicine);
    }

    public static TheoryData<MedicineInput> InvalidInputs =>
    [
        Napa with { GenericName = " " }, Napa with { BrandName = "" }, Napa with { Strength = " " },
        Napa with { Strength = "strong" }, Napa with { Form = (MedicineForm)99 },
        Napa with { GenericName = new string('x', 101) }, Napa with { BrandName = new string('x', 101) },
        Napa with { Strength = new string('5', 51) }
    ];

    [Theory, MemberData(nameof(InvalidInputs))]
    public async Task Add_and_update_reject_invalid_input(MedicineInput input)
    {
        var admin = Sample.ActorWith(Role.Admin);
        Assert.Equal(PharmacyOutcome.Invalid, (await _service.AddAsync(admin, input)).Outcome);
        Assert.Equal(PharmacyOutcome.Invalid, (await _service.UpdateAsync(admin, Sample.ItemId, input)).Outcome);
        await _medicines.DidNotReceiveWithAnyArgs().CreateAsync(default!);
        await _medicines.DidNotReceiveWithAnyArgs().UpdateDetailsAsync(default!);
    }

    [Fact]
    public async Task Add_accepts_the_longest_allowed_values() =>
        Assert.True((await _service.AddAsync(Sample.ActorWith(Role.Admin),
            new(new string('x', 100), new string('x', 100), new string('5', 50), MedicineForm.Other))).Succeeded);

    [Fact]
    public async Task Duplicates_are_reported()
    {
        _medicines.CreateAsync(default!).ReturnsForAnyArgs(false);
        _medicines.UpdateDetailsAsync(default!).ReturnsForAnyArgs(false);
        var admin = Sample.ActorWith(Role.Admin);
        Assert.Equal(PharmacyOutcome.Duplicate, (await _service.AddAsync(admin, Napa)).Outcome);
        Assert.Equal(PharmacyOutcome.Duplicate, (await _service.UpdateAsync(admin, Sample.ItemId, Napa)).Outcome);
    }

    [Fact]
    public async Task Pharmacists_cannot_edit_or_discontinue()
    {
        var pharmacist = Sample.ActorWith(Role.Pharmacist);
        Assert.Equal(PharmacyOutcome.AccessDenied, (await _service.UpdateAsync(pharmacist, Sample.ItemId, Napa)).Outcome);
        Assert.Equal(PharmacyOutcome.AccessDenied, (await _service.SetActiveAsync(pharmacist, Sample.ItemId, false)).Outcome);
        await _medicines.DidNotReceiveWithAnyArgs().UpdateDetailsAsync(default!);
        await _medicines.DidNotReceiveWithAnyArgs().SetActiveAsync(default!, default, default);
    }

    [Fact]
    public async Task Admin_can_edit_discontinue_and_restore()
    {
        var admin = Sample.ActorWith(Role.Admin);
        var updated = (await _service.UpdateAsync(admin, Sample.ItemId, Napa)).Value!;
        Assert.Equal((Sample.ItemId, "napa extra", Sample.Now), (updated.Id, updated.NormalizedBrandName, updated.UpdatedAt));
        Assert.False((await _service.SetActiveAsync(admin, Sample.ItemId, false)).Value!.IsActive);
        Assert.True((await _service.SetActiveAsync(admin, Sample.ItemId, true)).Value!.IsActive);
    }

    [Theory]
    [InlineData("not-an-id"), InlineData(""), InlineData(Sample.UnknownId)]
    public async Task Unknown_medicine_is_not_found(string id)
    {
        var admin = Sample.ActorWith(Role.Admin);
        Assert.Equal(PharmacyOutcome.NotFound, (await _service.GetAsync(admin, id)).Outcome);
        Assert.Equal(PharmacyOutcome.NotFound, (await _service.UpdateAsync(admin, id, Napa)).Outcome);
        Assert.Equal(PharmacyOutcome.NotFound, (await _service.SetActiveAsync(admin, id, false)).Outcome);
    }
}
