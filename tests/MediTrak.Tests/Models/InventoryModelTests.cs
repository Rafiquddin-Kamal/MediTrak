using MediTrack.Web.Models;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;

namespace MediTrack.Tests.Models;

public class MedicineTests
{
    [Theory]
    [InlineData("Napa", "napa"), InlineData("  Napa   Extra ", "napa extra"), InlineData("NAPA\tEXTRA", "napa extra"), InlineData("   ", "")]
    public void NormalizeName_ignores_case_and_extra_spaces(string name, string expected) =>
        Assert.Equal(expected, Medicine.NormalizeName(name));

    [Theory]
    [InlineData("500 mg"), InlineData("500mg"), InlineData(" 500  MG ")]
    public void NormalizeStrength_treats_the_same_strength_as_equal(string strength) =>
        Assert.Equal("500mg", Medicine.NormalizeStrength(strength));

    [Fact]
    public void NormalizeStrength_keeps_different_strengths_apart() =>
        Assert.NotEqual(Medicine.NormalizeStrength("0.5 mg"), Medicine.NormalizeStrength("5 mg"));

    [Fact]
    public void Form_is_stored_as_text() =>
        Assert.Equal("Syrup", new Medicine { Form = MedicineForm.Syrup }.ToBsonDocument()["form"].AsString);
}

public class InventoryBatchTests
{
    private static readonly DateOnly Today = new(2026, 3, 10);

    private static InventoryBatch Batch(int quantity = 10, int expiresInDays = 30) => new()
    {
        PharmacyId = "64b0000000000000000000b1",
        MedicineId = "64b0000000000000000000c1",
        Quantity = quantity,
        ExpiryDate = Today.AddDays(expiresInDays).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)
    };

    [Theory]
    [InlineData(-1, true), InlineData(0, true), InlineData(1, false)]
    public void IsExpired_from_the_expiry_date_on(int expiresInDays, bool expired) =>
        Assert.Equal(expired, Batch(expiresInDays: expiresInDays).IsExpired(Today));

    [Theory]
    [InlineData(-1, false), InlineData(0, false), InlineData(1, true), InlineData(10, true), InlineData(11, false)]
    public void CanDispense_only_from_one_up_to_what_is_left(int quantity, bool allowed) =>
        Assert.Equal(allowed, Batch(quantity: 10).CanDispense(quantity, Today));

    [Theory]
    [InlineData(0, false), InlineData(1, true)]
    public void CanDispense_refuses_an_expired_batch(int expiresInDays, bool allowed) =>
        Assert.Equal(allowed, Batch(expiresInDays: expiresInDays).CanDispense(1, Today));

    [Fact]
    public void Expiry_date_is_unchanged_after_saving_and_loading()
    {
        var loaded = BsonSerializer.Deserialize<InventoryBatch>(Batch(expiresInDays: 1).ToBson());
        Assert.Equal(new DateTime(2026, 3, 11, 0, 0, 0, DateTimeKind.Utc), loaded.ExpiryDate);
        Assert.Equal(DateTimeKind.Utc, loaded.ExpiryDate.Kind);
    }

    [Fact]
    public void NormalizeBatchNumber_trims_and_upper_cases() =>
        Assert.Equal("AB-12", InventoryBatch.NormalizeBatchNumber(" ab-12 "));
}

public class StockSettingTests
{
    [Theory]
    [InlineData(0, true), InlineData(19, true), InlineData(20, true), InlineData(21, false)]
    public void IsLow_at_or_below_the_threshold(int usableQuantity, bool low) =>
        Assert.Equal(low, new StockSetting { LowStockThreshold = 20 }.IsLow(usableQuantity));
}
