using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace MediTrack.Tests.Repositories;

/// <summary>F19 on a real database: the transaction, and what happens when two pharmacists act at once.</summary>
[Collection("mongo")]
public sealed class PharmacyOrderRepositoryTests(MongoFixture fixture)
{
    private static readonly DateOnly Today = new(2026, 3, 10);
    private readonly string _pharmacy = NewId(), _medicine = NewId(), _second = NewId(), _prescription = NewId(), _patient = NewId();

    private static string NewId() => ObjectId.GenerateNewId().ToString();

    private MongoDbContext Db => fixture.RequireTransactions();
    private PharmacyOrderRepository Orders => new(Db);

    private Task AddBatch(string number, int quantity, int expiresInDays, string? medicine = null, string? pharmacy = null) =>
        Db.InventoryBatches.InsertOneAsync(new InventoryBatch
        {
            PharmacyId = pharmacy ?? _pharmacy, MedicineId = medicine ?? _medicine, BatchNumber = number, Quantity = quantity,
            ExpiryDate = Today.AddDays(expiresInDays).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), CreatedAt = Sample.Now
        });

    private Task AddPrescription(int quantity, bool latest = true)
    {
        PrescriptionItem Item(string id) => new() { MedicineId = id, GenericName = "g", BrandName = "b", Strength = "1", Quantity = quantity };
        return Db.Prescriptions.InsertOneAsync(new Prescription
        {
            Id = _prescription, EncounterId = NewId(), IsLatest = latest, PatientId = _patient, DoctorId = Sample.DoctorId,
            VerificationCode = Prescription.NewVerificationCode(), Items = [Item(_medicine), Item(_second)]
        });
    }

    private PharmacyOrder Order(int quantity, int second = 0)
    {
        var order = new PharmacyOrder
        {
            Id = NewId(), PrescriptionId = _prescription, PharmacyId = _pharmacy, PatientId = _patient, FilledByUserId = Sample.UnknownId, CreatedAt = Sample.Now,
            Items = [new OrderItem { PrescribedMedicineId = _medicine, MedicineId = _medicine, Quantity = quantity }]
        };
        if (second > 0) order.Items.Add(new OrderItem { PrescribedMedicineId = _second, MedicineId = _second, Quantity = second });
        return order;
    }

    private async Task<Dictionary<string, int>> Stock() =>
        (await Db.InventoryBatches.Find(b => b.PharmacyId == _pharmacy).ToListAsync()).ToDictionary(b => b.BatchNumber, b => b.Quantity);

    private async Task<(int First, int Second, int Total)> Dispensed()
    {
        var p = await Db.Prescriptions.Find(x => x.Id == _prescription).SingleAsync();
        return (p.Items[0].Dispensed, p.Items[1].Dispensed, p.DispensedTotal);
    }

    [Fact]
    public async Task Order_spans_two_batches_earliest_expiry_first_and_skips_expired_stock()
    {
        await AddPrescription(20);
        await AddBatch("LATE", 50, 300);
        await AddBatch("SOON", 8, 10);
        await AddBatch("EXPIRED", 50, 0);

        var order = Order(12);
        Assert.Equal(OrderWriteResult.Saved, await Orders.FillAsync(order, Today));

        Assert.Equal([("SOON", 8), ("LATE", 4)], order.Items[0].Batches.Select(b => (b.BatchNumber, b.Quantity)));
        Assert.Equal(new Dictionary<string, int> { ["LATE"] = 46, ["SOON"] = 0, ["EXPIRED"] = 50 }, await Stock());
        Assert.Equal((12, 0, 12), await Dispensed());
        Assert.Equal(2, (await Orders.GetAsync(order.Id!, _pharmacy))!.Items[0].Batches.Count);
        Assert.Null(await Orders.GetAsync(order.Id!, NewId()));
        Assert.Single(await Orders.GetByPatientAsync(_patient, 10));
    }

    [Fact]
    public async Task Shortage_of_the_second_medicine_rolls_back_the_first()
    {
        await AddPrescription(10);
        await AddBatch("A", 50, 30);
        await AddBatch("B", 3, 30, _second);

        Assert.Equal(OrderWriteResult.InsufficientStock, await Orders.FillAsync(Order(10, second: 4), Today));

        Assert.Equal(new Dictionary<string, int> { ["A"] = 50, ["B"] = 3 }, await Stock());
        Assert.Equal((0, 0, 0), await Dispensed());
        Assert.Empty(await Orders.GetByPatientAsync(_patient, 10));
    }

    [Fact]
    public async Task Prescription_is_never_overfilled()
    {
        await AddPrescription(10);
        await AddBatch("A", 50, 30);
        Assert.Equal(OrderWriteResult.Saved, await Orders.FillAsync(Order(6), Today));
        Assert.Equal(OrderWriteResult.Changed, await Orders.FillAsync(Order(5), Today));
        Assert.Equal(OrderWriteResult.Saved, await Orders.FillAsync(Order(4), Today));
        Assert.Equal((10, 0, 10), await Dispensed());
        Assert.Equal(40, (await Stock())["A"]);
    }

    [Fact]
    public async Task Replaced_version_cannot_be_filled()
    {
        await AddPrescription(10, latest: false);
        await AddBatch("A", 50, 30);
        Assert.Equal(OrderWriteResult.Changed, await Orders.FillAsync(Order(1), Today));
        Assert.Equal(50, (await Stock())["A"]);
    }

    [Fact]
    public async Task Simultaneous_fills_of_one_prescription_stay_within_its_quantity()
    {
        await AddPrescription(10);
        await AddBatch("A", 100, 30);
        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Orders.FillAsync(Order(4), Today)));
        Assert.Equal(2, results.Count(r => r == OrderWriteResult.Saved));
        Assert.Equal((8, 0, 8), await Dispensed());
        Assert.Equal(92, (await Stock())["A"]);
    }

    [Fact]
    public async Task Simultaneous_fills_never_take_more_than_the_stock()
    {
        await AddPrescription(100);
        await AddBatch("A", 7, 30);
        await AddBatch("B", 3, 60);
        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Orders.FillAsync(Order(4), Today)));
        Assert.Equal(2, results.Count(r => r == OrderWriteResult.Saved));
        Assert.Equal(2, (await Stock()).Values.Sum());
        Assert.Equal((8, 0, 8), await Dispensed());
    }

    [Fact]
    public async Task Cancelling_puts_everything_back_once()
    {
        await AddPrescription(20);
        await AddBatch("A", 8, 10);
        await AddBatch("B", 50, 30);
        await AddBatch("C", 50, 30, _second);
        var order = Order(12, second: 5);
        await Orders.FillAsync(order, Today);

        var results = await Task.WhenAll(Orders.CancelAsync(order, Sample.Now), Orders.CancelAsync(order, Sample.Now));

        Assert.Single(results, OrderWriteResult.Saved);
        Assert.Equal(new Dictionary<string, int> { ["A"] = 8, ["B"] = 50, ["C"] = 50 }, await Stock());
        Assert.Equal((0, 0, 0), await Dispensed());
        Assert.Equal(OrderWriteResult.Changed, await Orders.SetStatusAsync(order.Id!, _pharmacy, PharmacyOrderStatus.Preparing, PharmacyOrderStatus.Ready, Sample.Now));
    }

    [Fact]
    public async Task Usable_stock_per_pharmacy_leaves_out_expired_batches_and_other_medicines()
    {
        var other = NewId();
        await AddBatch("A", 5, 30);
        await AddBatch("B", 6, 1);
        await AddBatch("C", 50, 0);
        await AddBatch("D", 9, 30, NewId());
        await AddBatch("E", 3, 30, pharmacy: other);
        var stock = await new InventoryRepository(Db).GetUsableByPharmacyAsync([_medicine], Today);
        Assert.Equal(new[] { new UsableStock(_pharmacy, _medicine, 11), new UsableStock(other, _medicine, 3) }.OrderBy(s => s.Quantity), stock.OrderBy(s => s.Quantity));
    }

    [Fact]
    public async Task Equivalents_have_the_same_generic_strength_and_form_and_are_active()
    {
        var generic = "g" + _medicine;
        var repository = new MedicineRepository(Db);
        Medicine Med(string brand, string strength = "500mg", MedicineForm form = MedicineForm.Tablet, bool active = true) => new()
        {
            GenericName = generic, BrandName = brand, Strength = strength, Form = form, IsActive = active, CreatedAt = Sample.Now,
            NormalizedGenericName = generic, NormalizedBrandName = brand, NormalizedStrength = strength
        };
        foreach (var m in new[] { Med("b"), Med("a"), Med("c", "665mg"), Med("d", form: MedicineForm.Syrup), Med("e", active: false) })
            Assert.True(await repository.CreateAsync(m));
        Assert.Equal(["a", "b"], (await repository.GetEquivalentsAsync(generic, "500mg", MedicineForm.Tablet)).Select(m => m.BrandName));
    }
}
