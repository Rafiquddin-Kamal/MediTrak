using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace MediTrack.Tests.Repositories;

[Collection("mongo")]
public sealed class MedicineRepositoryTests(MongoFixture fixture)
{
    private MedicineRepository Repository => new(fixture.Context);

    /// <summary>A unique word per test, because all repository tests share one database.</summary>
    private readonly string _tag = Guid.NewGuid().ToString("N");

    private Medicine New(string brand = "Napa", string strength = "500 mg", MedicineForm form = MedicineForm.Tablet)
    {
        var generic = "Paracetamol " + _tag;
        return new Medicine
        {
            GenericName = generic, BrandName = brand, Strength = strength, Form = form, CreatedAt = Sample.Now,
            NormalizedGenericName = Medicine.NormalizeName(generic),
            NormalizedBrandName = Medicine.NormalizeName(brand),
            NormalizedStrength = Medicine.NormalizeStrength(strength)
        };
    }

    [Fact]
    public async Task Create_refuses_the_same_medicine_written_differently()
    {
        Assert.True(await Repository.CreateAsync(New("Napa", "500 mg")));
        Assert.False(await Repository.CreateAsync(New(" NAPA ", "500MG")));
    }

    [Fact]
    public async Task Create_allows_another_brand_strength_or_form()
    {
        Assert.True(await Repository.CreateAsync(New()));
        Assert.True(await Repository.CreateAsync(New(brand: "Ace")));
        Assert.True(await Repository.CreateAsync(New(strength: "665 mg")));
        Assert.True(await Repository.CreateAsync(New(form: MedicineForm.Capsule)));
    }

    [Fact]
    public async Task Update_saves_changes_but_refuses_to_duplicate_another_medicine()
    {
        var napa = New("Napa");
        var ace = New("Ace");
        await Repository.CreateAsync(napa);
        await Repository.CreateAsync(ace);

        ace.Strength = "665 mg";
        ace.NormalizedStrength = Medicine.NormalizeStrength(ace.Strength);
        Assert.True(await Repository.UpdateDetailsAsync(ace));
        Assert.Equal("665 mg", (await Repository.GetByIdAsync(ace.Id!))!.Strength);

        var clash = New("Napa");
        clash.Id = ace.Id;
        Assert.False(await Repository.UpdateDetailsAsync(clash));
        Assert.Equal("Ace", (await Repository.GetByIdAsync(ace.Id!))!.BrandName);
    }

    [Fact]
    public async Task Search_finds_part_of_either_name_and_hides_inactive_medicines()
    {
        var napa = New("Napa " + _tag);
        var ace = New("Ace");
        await Repository.CreateAsync(napa);
        await Repository.CreateAsync(ace);

        Assert.Equal([ace.Id, napa.Id], (await Repository.SearchAsync("PARACETAMOL  " + _tag, false)).Select(m => m.Id));
        Assert.Equal([napa.Id], (await Repository.SearchAsync("napa " + _tag, false)).Select(m => m.Id));

        Assert.True(await Repository.SetActiveAsync(ace.Id!, false, Sample.Now));
        Assert.Equal([napa.Id], (await Repository.SearchAsync(_tag, false)).Select(m => m.Id));
        Assert.Equal(2, (await Repository.SearchAsync(_tag, true)).Count);
    }

    [Fact]
    public async Task Search_treats_special_characters_as_plain_text()
    {
        await Repository.CreateAsync(New());
        Assert.Empty(await Repository.SearchAsync(".*" + _tag, true));
        Assert.Empty(await Repository.SearchAsync("(", true));
    }

    [Fact]
    public async Task GetByIds_returns_only_the_requested_medicines()
    {
        var napa = New("Napa");
        await Repository.CreateAsync(napa);
        await Repository.CreateAsync(New("Ace"));
        Assert.Equal([napa.Id], (await Repository.GetByIdsAsync([napa.Id!, Sample.UnknownId])).Select(m => m.Id));
    }
}

[Collection("mongo")]
public sealed class InventoryRepositoryTests(MongoFixture fixture)
{
    private static readonly DateOnly Today = new(2026, 3, 10);

    private readonly string _pharmacy = ObjectId.GenerateNewId().ToString();
    private readonly string _otherPharmacy = ObjectId.GenerateNewId().ToString();
    private readonly string _medicine = ObjectId.GenerateNewId().ToString();

    private InventoryRepository Repository => new(fixture.Context);

    private async Task<InventoryBatch> AddAsync(string number = "B1", int quantity = 10, int expiresInDays = 30, string? pharmacy = null, string? medicine = null)
    {
        var batch = New(number, quantity, expiresInDays, pharmacy, medicine);
        Assert.True(await Repository.CreateBatchAsync(batch));
        return batch;
    }

    private InventoryBatch New(string number, int quantity = 10, int expiresInDays = 30, string? pharmacy = null, string? medicine = null) => new()
    {
        PharmacyId = pharmacy ?? _pharmacy, MedicineId = medicine ?? _medicine, BatchNumber = number, Quantity = quantity,
        ExpiryDate = Today.AddDays(expiresInDays).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), CreatedAt = Sample.Now
    };

    private async Task<int> QuantityOf(InventoryBatch batch) =>
        (await Repository.GetBatchAsync(batch.Id!, batch.PharmacyId))!.Quantity;

    [Fact]
    public async Task Create_refuses_a_duplicate_batch_only_within_the_same_pharmacy_and_medicine()
    {
        await AddAsync("B1");
        Assert.False(await Repository.CreateBatchAsync(New("B1", quantity: 99)));
        await AddAsync("B2");
        await AddAsync("B1", pharmacy: _otherPharmacy);
        await AddAsync("B1", medicine: ObjectId.GenerateNewId().ToString());
    }

    [Fact]
    public async Task Batches_are_listed_earliest_expiry_first_for_one_pharmacy()
    {
        await AddAsync("LATE", expiresInDays: 60);
        await AddAsync("EXPIRED", expiresInDays: -1);
        await AddAsync("SOON", expiresInDays: 5);
        await AddAsync("OTHER", pharmacy: _otherPharmacy);
        Assert.Equal(["EXPIRED", "SOON", "LATE"], (await Repository.GetBatchesAsync(_pharmacy)).Select(b => b.BatchNumber));
    }

    [Fact]
    public async Task Usable_totals_add_up_batches_and_ignore_expired_ones()
    {
        var second = ObjectId.GenerateNewId().ToString();
        await AddAsync("A", quantity: 10, expiresInDays: 1);
        await AddAsync("B", quantity: 5);
        await AddAsync("TODAY", quantity: 100, expiresInDays: 0);
        await AddAsync("C", quantity: 7, medicine: second);
        await AddAsync("A", quantity: 100, pharmacy: _otherPharmacy);

        var totals = await Repository.GetUsableTotalsAsync(_pharmacy, Today);

        Assert.Equal(2, totals.Count);
        Assert.Equal(15, totals[_medicine]);
        Assert.Equal(7, totals[second]);
    }

    [Fact]
    public async Task Dispense_can_empty_a_batch_but_not_go_below_zero()
    {
        var batch = await AddAsync(quantity: 10);
        Assert.False(await Repository.TryDispenseAsync(batch.Id!, _pharmacy, 11, Today, Sample.Now));
        Assert.Equal(10, await QuantityOf(batch));
        Assert.True(await Repository.TryDispenseAsync(batch.Id!, _pharmacy, 10, Today, Sample.Now));
        Assert.Equal(0, await QuantityOf(batch));
        Assert.False(await Repository.TryDispenseAsync(batch.Id!, _pharmacy, 1, Today, Sample.Now));
    }

    [Theory]
    [InlineData(-1, false), InlineData(0, false), InlineData(1, true)]
    public async Task Dispense_refuses_expired_batches(int expiresInDays, bool allowed)
    {
        var batch = await AddAsync(expiresInDays: expiresInDays);
        Assert.Equal(allowed, await Repository.TryDispenseAsync(batch.Id!, _pharmacy, 1, Today, Sample.Now));
        Assert.Equal(allowed ? 9 : 10, await QuantityOf(batch));
    }

    [Theory]
    [InlineData(0), InlineData(-5)]
    public async Task Dispense_rejects_a_quantity_that_is_not_positive(int quantity)
    {
        var batch = await AddAsync();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            Repository.TryDispenseAsync(batch.Id!, _pharmacy, quantity, Today, Sample.Now));
        Assert.Equal(10, await QuantityOf(batch));
    }

    [Fact]
    public async Task Twenty_simultaneous_sales_never_oversell()
    {
        var batch = await AddAsync(quantity: 10);
        var results = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => Repository.TryDispenseAsync(batch.Id!, _pharmacy, 1, Today, Sample.Now)));
        Assert.Equal(10, results.Count(sold => sold));
        Assert.Equal(0, await QuantityOf(batch));
    }

    [Fact]
    public async Task Another_pharmacy_cannot_see_or_change_a_batch()
    {
        var batch = await AddAsync();
        Assert.Null(await Repository.GetBatchAsync(batch.Id!, _otherPharmacy));
        Assert.False(await Repository.SetQuantityAsync(batch.Id!, _otherPharmacy, 10, 0, Sample.Now));
        Assert.False(await Repository.TryDispenseAsync(batch.Id!, _otherPharmacy, 1, Today, Sample.Now));
        Assert.Equal(10, await QuantityOf(batch));
    }

    [Fact]
    public async Task SetQuantity_does_not_overwrite_a_sale_made_in_the_meantime()
    {
        var batch = await AddAsync(quantity: 10);
        await Repository.TryDispenseAsync(batch.Id!, _pharmacy, 3, Today, Sample.Now);
        Assert.False(await Repository.SetQuantityAsync(batch.Id!, _pharmacy, expectedQuantity: 10, newQuantity: 20, Sample.Now));
        Assert.True(await Repository.SetQuantityAsync(batch.Id!, _pharmacy, expectedQuantity: 7, newQuantity: 20, Sample.Now));
        Assert.Equal(20, await QuantityOf(batch));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            Repository.SetQuantityAsync(batch.Id!, _pharmacy, 20, -1, Sample.Now));
    }

    [Fact]
    public async Task Threshold_is_replaced_not_duplicated_and_kept_per_pharmacy()
    {
        await Repository.SaveThresholdAsync(_pharmacy, _medicine, 20, Sample.Now);
        await Repository.SaveThresholdAsync(_pharmacy, _medicine, 5, Sample.Now);
        await Repository.SaveThresholdAsync(_otherPharmacy, _medicine, 50, Sample.Now);
        var setting = Assert.Single(await Repository.GetSettingsAsync(_pharmacy));
        Assert.Equal(5, setting.LowStockThreshold);
        Assert.Equal(_medicine, setting.MedicineId);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            Repository.SaveThresholdAsync(_pharmacy, _medicine, -1, Sample.Now));
    }
}

[Collection("mongo")]
public sealed class PharmacistProfileRepositoryTests(MongoFixture fixture)
{
    [Fact]
    public async Task Assign_creates_the_link_then_moves_it_to_another_pharmacy()
    {
        var repository = new PharmacistProfileRepository(fixture.Context);
        var user = ObjectId.GenerateNewId().ToString();
        var first = ObjectId.GenerateNewId().ToString();
        var second = ObjectId.GenerateNewId().ToString();
        Assert.Null(await repository.GetByUserIdAsync(user));

        await repository.AssignAsync(user, first, Sample.Now);
        Assert.Equal(first, (await repository.GetByUserIdAsync(user))!.PharmacyId);
        Assert.Equal(user, Assert.Single(await repository.GetByPharmacyAsync(first)).Id);

        await repository.AssignAsync(user, second, Sample.Now.AddDays(1));
        var moved = (await repository.GetByUserIdAsync(user))!;
        Assert.Equal(second, moved.PharmacyId);
        Assert.Equal(Sample.Now, moved.CreatedAt);
        Assert.Empty(await repository.GetByPharmacyAsync(first));
    }
}
