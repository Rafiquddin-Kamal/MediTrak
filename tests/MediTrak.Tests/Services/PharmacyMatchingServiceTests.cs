using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using NSubstitute;

namespace MediTrack.Tests.Services;

public class PharmacyMatchingServiceTests
{
    private const string Napa = "64b0000000000000000000c1", Ace = "64b0000000000000000000c2", Seclo = "64b0000000000000000000c3";
    private const string PrescriptionId = "64b0000000000000000000f1";

    private readonly IPrescriptionService _prescriptions = Substitute.For<IPrescriptionService>();
    private readonly IInventoryRepository _inventory = Substitute.For<IInventoryRepository>();
    private readonly IMedicineRepository _medicines = Substitute.For<IMedicineRepository>();
    private readonly IPharmacyRepository _pharmacies = Substitute.For<IPharmacyRepository>();
    private readonly PharmacyMatchingService _service;
    private readonly Prescription _prescription = new() { Id = PrescriptionId, Items = [Item(Napa, "Paracetamol", "Napa", "500 mg", 10), Item(Seclo, "Omeprazole", "Seclo", "20 mg", 20)] };

    public PharmacyMatchingServiceTests()
    {
        _service = new PharmacyMatchingService(_prescriptions, _inventory, _medicines, _pharmacies, new FixedClock(Sample.Now), new ClinicTime("Asia/Dhaka"));
        _prescriptions.GetAsync(default!, default!).ReturnsForAnyArgs(_ => PharmacyResult<PrescriptionDetails>.Ok(new PrescriptionDetails(_prescription, [])));
        _pharmacies.GetActiveAsync().Returns([new Pharmacy { Id = "p1", Name = "Beta" }, new Pharmacy { Id = "p2", Name = "alpha" }, new Pharmacy { Id = "p3", Name = "Gamma" }]);
        _medicines.GetEquivalentsAsync(default!, default!, default).ReturnsForAnyArgs([]);
        // Only the 500 mg brand is returned for 500 mg: the repository compares generic, strength and form.
        _medicines.GetEquivalentsAsync("paracetamol", "500mg", MedicineForm.Tablet).Returns(
            [new Medicine { Id = Napa, BrandName = "Napa", Strength = "500 mg" }, new Medicine { Id = Ace, BrandName = "Ace", Strength = "500 mg" }]);
    }

    private static PrescriptionItem Item(string id, string generic, string brand, string strength, int quantity) =>
        new() { MedicineId = id, GenericName = generic, BrandName = brand, Strength = strength, Quantity = quantity };

    private void Stock(params UsableStock[] stock) => _inventory.GetUsableByPharmacyAsync(default!, default).ReturnsForAnyArgs([.. stock]);

    private async Task<IReadOnlyList<PharmacyMatch>> Find() => (await _service.FindAsync(Sample.Patient, PrescriptionId)).Value!.Pharmacies;

    [Fact]
    public async Task Pharmacies_are_ranked_by_the_share_they_can_fill()
    {
        Stock(new UsableStock("p1", Napa, 5), new UsableStock("p2", Napa, 100), new UsableStock("p2", Seclo, 20));
        var matches = await Find();
        // p3 has nothing and is left out. p1: half of one medicine and none of the other.
        Assert.Equal([("p2", 1m), ("p1", 0.25m)], matches.Select(m => (m.Pharmacy.Id!, m.ShareWithSubstitutes)));
        Assert.Null(matches[1].Items[1].Option);
        Assert.Equal(5, matches[1].Items[0].Fillable);
    }

    [Fact]
    public async Task No_stock_anywhere_gives_an_empty_list()
    {
        Stock();
        Assert.Empty(await Find());
    }

    [Fact]
    public async Task Substitute_is_marked_and_ranks_below_the_prescribed_brand()
    {
        Stock(new UsableStock("p1", Napa, 10), new UsableStock("p2", Ace, 10));
        var matches = await Find();
        Assert.Equal(["p1", "p2"], matches.Select(m => m.Pharmacy.Id));
        Assert.Equal((0.5m, 0.5m), (matches[0].ShareWithSubstitutes, matches[0].ExactShare));
        Assert.Equal((0.5m, 0m), (matches[1].ShareWithSubstitutes, matches[1].ExactShare));
        Assert.True(matches[1].Items[0].Option!.IsSubstitute);
    }

    [Fact]
    public async Task Substitute_is_not_offered_while_the_brand_is_in_stock()
    {
        Stock(new UsableStock("p1", Napa, 1), new UsableStock("p1", Ace, 100));
        var option = (await Find())[0].Items[0].Option!;
        Assert.Equal((Napa, false), (option.MedicineId, option.IsSubstitute));
    }

    [Fact]
    public async Task Only_open_units_count()
    {
        (_prescription.Items[0].Dispensed, _prescription.Items[1].Dispensed) = (10, 15);
        Stock(new UsableStock("p1", Seclo, 5));
        var item = Assert.Single(Assert.Single(await Find()).Items);
        Assert.Equal((5, 5), (item.Needed, item.Fillable));
    }

    [Fact]
    public async Task Todays_date_in_Dhaka_decides_what_has_expired()
    {
        Stock();
        await Find();
        await _inventory.Received(1).GetUsableByPharmacyAsync(
            Arg.Is<IReadOnlyCollection<string>>(ids => ids.Order().SequenceEqual(new[] { Napa, Ace, Seclo }.Order())), new DateOnly(2026, 3, 10));
    }

    [Fact]
    public async Task Refused_replaced_or_filled_prescriptions_are_not_matched()
    {
        _prescription.IsLatest = false;
        Assert.Equal(PharmacyOutcome.Changed, (await _service.FindAsync(Sample.Patient, PrescriptionId)).Outcome);
        _prescription.IsLatest = true;
        _prescription.Items.ForEach(i => i.Dispensed = i.Quantity);
        Assert.Equal(PharmacyOutcome.Invalid, (await _service.FindAsync(Sample.Patient, PrescriptionId)).Outcome);
        _prescriptions.GetAsync(default!, default!).ReturnsForAnyArgs(PharmacyResult<PrescriptionDetails>.Fail(PharmacyOutcome.AccessDenied, "no"));
        Assert.Equal(PharmacyOutcome.AccessDenied, (await _service.FindAsync(Sample.Patient, PrescriptionId)).Outcome);
    }
}
