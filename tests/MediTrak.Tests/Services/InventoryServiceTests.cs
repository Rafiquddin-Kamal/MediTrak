using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MediTrack.Tests.Services;

public class InventoryServiceTests
{
    private const string UserId = "64b000000000000000000021";
    private const string ColleagueId = "64b000000000000000000022";
    private const string PharmacyId = "64b0000000000000000000b1";
    private const string MedicineId = "64b0000000000000000000c1";
    private const string BatchId = "64b0000000000000000000d1";

    private static readonly RecordActor Pharmacist = new(UserId, "Phil", Role.Pharmacist);
    private static readonly RecordActor Admin = Sample.ActorWith(Role.Admin);

    /// <summary>The Dhaka date at Sample.Now.</summary>
    private static readonly DateOnly Today = new(2026, 3, 10);

    private readonly IInventoryRepository _inventory = Substitute.For<IInventoryRepository>();
    private readonly IMedicineRepository _medicines = Substitute.For<IMedicineRepository>();
    private readonly IPharmacyRepository _pharmacies = Substitute.For<IPharmacyRepository>();
    private readonly IPharmacistProfileRepository _profiles = Substitute.For<IPharmacistProfileRepository>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly FixedClock _clock = new(Sample.Now);
    private readonly Pharmacy _pharmacy = new() { Id = PharmacyId, Name = "Demo" };
    private readonly Medicine _medicine = new() { Id = MedicineId, BrandName = "Napa", Strength = "500 mg", NormalizedGenericName = "paracetamol" };
    private readonly InventoryService _service;

    public InventoryServiceTests()
    {
        _service = new InventoryService(_inventory, _medicines, _pharmacies, _profiles, _users, _notifications,
            _clock, new ClinicTime("Asia/Dhaka"), NullLogger<InventoryService>.Instance);
        _profiles.GetByUserIdAsync(UserId).Returns(new PharmacistProfile { Id = UserId, PharmacyId = PharmacyId });
        _profiles.GetByPharmacyAsync(PharmacyId).Returns(
            [new PharmacistProfile { Id = UserId, PharmacyId = PharmacyId }, new PharmacistProfile { Id = ColleagueId, PharmacyId = PharmacyId }]);
        _pharmacies.GetByIdAsync(PharmacyId).Returns(_pharmacy);
        _medicines.GetByIdAsync(MedicineId).Returns(_medicine);
        _medicines.GetByIdsAsync(default!).ReturnsForAnyArgs([_medicine]);
        _inventory.GetBatchesAsync(PharmacyId).Returns([]);
        _inventory.GetSettingsAsync(PharmacyId).Returns([]);
        _inventory.CreateBatchAsync(default!).ReturnsForAnyArgs(true);
        _inventory.SetQuantityAsync(default!, default!, default, default, default).ReturnsForAnyArgs(true);
        _inventory.TryDispenseAsync(default!, default!, default, default, default).ReturnsForAnyArgs(true);
        SetTotal(1000);
    }

    private static InventoryBatch Batch(int quantity = 50, int expiresInDays = 30) => new()
    {
        Id = BatchId, PharmacyId = PharmacyId, MedicineId = MedicineId, BatchNumber = "B1", Quantity = quantity,
        ExpiryDate = Today.AddDays(expiresInDays).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)
    };

    private void Store(InventoryBatch batch) => _inventory.GetBatchAsync(BatchId, PharmacyId).Returns(batch);
    private void SetTotal(int total) =>
        _inventory.GetUsableTotalsAsync(PharmacyId, Arg.Any<DateOnly>()).Returns(new Dictionary<string, int> { [MedicineId] = total });
    private void SetLimit(int limit) => _inventory.GetSettingsAsync(PharmacyId)
        .Returns([new StockSetting { PharmacyId = PharmacyId, MedicineId = MedicineId, LowStockThreshold = limit }]);

    private static BatchInput Input(int quantity = 100, int expiresInDays = 30, string number = " b-1 ", string medicine = MedicineId) =>
        new(medicine, number, quantity, Today.AddDays(expiresInDays));

    private Task AssertNoNotification() => _notifications.DidNotReceiveWithAnyArgs().SendAsync(default!, default, default!, default!);

    // ---------------------------------------------------------------- who may do what

    [Theory]
    [InlineData(Role.Patient), InlineData(Role.Doctor), InlineData(Role.Receptionist), InlineData(Role.Admin)]
    public async Task Only_pharmacists_manage_stock(Role role)
    {
        Store(Batch());
        var actor = new RecordActor(UserId, "x", role);
        Assert.Equal(PharmacyOutcome.AccessDenied, (await _service.GetOverviewAsync(actor)).Outcome);
        Assert.Equal(PharmacyOutcome.AccessDenied, (await _service.AddBatchAsync(actor, Input())).Outcome);
        Assert.Equal(PharmacyOutcome.AccessDenied, (await _service.AdjustQuantityAsync(actor, BatchId, 50, 1)).Outcome);
        Assert.Equal(PharmacyOutcome.AccessDenied, (await _service.DispenseAsync(actor, BatchId, 1)).Outcome);
        Assert.Equal(PharmacyOutcome.AccessDenied, (await _service.SetLowStockThresholdAsync(actor, MedicineId, 1)).Outcome);
    }

    [Fact]
    public async Task Pharmacist_without_an_active_pharmacy_is_refused()
    {
        Assert.Equal(PharmacyOutcome.NotAssigned, (await _service.GetOverviewAsync(Pharmacist with { Id = ColleagueId })).Outcome);
        _pharmacy.IsActive = false;
        Assert.Equal(PharmacyOutcome.NotAssigned, (await _service.AddBatchAsync(Pharmacist, Input())).Outcome);
    }

    [Fact]
    public async Task Batch_of_another_pharmacy_or_with_a_bad_id_is_not_found()
    {
        // GetBatchAsync returns null for it, because it filters by the pharmacist's own pharmacy.
        foreach (var id in new[] { BatchId, "not-an-id" })
        {
            Assert.Equal(PharmacyOutcome.NotFound, (await _service.DispenseAsync(Pharmacist, id, 1)).Outcome);
            Assert.Equal(PharmacyOutcome.NotFound, (await _service.AdjustQuantityAsync(Pharmacist, id, 1, 2)).Outcome);
        }
        await _inventory.DidNotReceiveWithAnyArgs().TryDispenseAsync(default!, default!, default, default, default);
    }

    // ---------------------------------------------------------------- adding batches

    [Fact]
    public async Task AddBatch_saves_to_the_pharmacists_own_pharmacy()
    {
        var batch = (await _service.AddBatchAsync(Pharmacist, Input())).Value!;
        Assert.Equal((PharmacyId, MedicineId, "B-1", 100), (batch.PharmacyId, batch.MedicineId, batch.BatchNumber, batch.Quantity));
        Assert.Equal(new DateTime(2026, 4, 9, 0, 0, 0, DateTimeKind.Utc), batch.ExpiryDate);
        Assert.Equal(Sample.Now, batch.CreatedAt);
    }

    [Theory]
    [InlineData(-1, false), InlineData(0, false), InlineData(1, true)]
    public async Task AddBatch_needs_an_expiry_date_after_today(int expiresInDays, bool accepted) =>
        Assert.Equal(accepted ? PharmacyOutcome.Success : PharmacyOutcome.Expired,
            (await _service.AddBatchAsync(Pharmacist, Input(expiresInDays: expiresInDays))).Outcome);

    [Theory]
    [InlineData(-1, false), InlineData(0, false), InlineData(1, true), InlineData(100_000, true), InlineData(100_001, false)]
    public async Task AddBatch_checks_the_quantity(int quantity, bool accepted) =>
        Assert.Equal(accepted ? PharmacyOutcome.Success : PharmacyOutcome.Invalid,
            (await _service.AddBatchAsync(Pharmacist, Input(quantity))).Outcome);

    [Fact]
    public async Task AddBatch_checks_the_batch_number()
    {
        Assert.Equal(PharmacyOutcome.Invalid, (await _service.AddBatchAsync(Pharmacist, Input(number: " "))).Outcome);
        Assert.Equal(PharmacyOutcome.Invalid, (await _service.AddBatchAsync(Pharmacist, Input(number: new string('x', 51)))).Outcome);
        Assert.True((await _service.AddBatchAsync(Pharmacist, Input(number: new string('x', 50)))).Succeeded);
    }

    [Fact]
    public async Task AddBatch_reports_a_duplicate_and_refuses_unknown_or_discontinued_medicines()
    {
        _inventory.CreateBatchAsync(default!).ReturnsForAnyArgs(false);
        Assert.Equal(PharmacyOutcome.Duplicate, (await _service.AddBatchAsync(Pharmacist, Input())).Outcome);
        Assert.Equal(PharmacyOutcome.NotFound, (await _service.AddBatchAsync(Pharmacist, Input(medicine: Sample.UnknownId))).Outcome);
        _medicine.IsActive = false;
        Assert.Equal(PharmacyOutcome.Invalid, (await _service.AddBatchAsync(Pharmacist, Input())).Outcome);
    }

    // ---------------------------------------------------------------- dispensing

    [Theory]
    [InlineData(0, PharmacyOutcome.Invalid), InlineData(1, PharmacyOutcome.Success), InlineData(50, PharmacyOutcome.Success), InlineData(51, PharmacyOutcome.InsufficientStock)]
    public async Task Dispense_allows_one_up_to_what_is_left(int quantity, PharmacyOutcome expected)
    {
        Store(Batch(quantity: 50));
        var result = await _service.DispenseAsync(Pharmacist, BatchId, quantity);
        Assert.Equal(expected, result.Outcome);
        if (result.Succeeded) Assert.Equal(50 - quantity, result.Value!.Quantity);
        else await _inventory.DidNotReceiveWithAnyArgs().TryDispenseAsync(default!, default!, default, default, default);
    }

    [Theory]
    [InlineData(-1, PharmacyOutcome.Expired), InlineData(0, PharmacyOutcome.Expired), InlineData(1, PharmacyOutcome.Success)]
    public async Task Dispense_refuses_expired_batches(int expiresInDays, PharmacyOutcome expected)
    {
        Store(Batch(expiresInDays: expiresInDays));
        Assert.Equal(expected, (await _service.DispenseAsync(Pharmacist, BatchId, 1)).Outcome);
    }

    [Theory]
    [InlineData(17, 59, PharmacyOutcome.Success), InlineData(18, 0, PharmacyOutcome.Expired)]
    public async Task Batch_expires_at_midnight_in_Dhaka_not_in_UTC(int utcHour, int utcMinute, PharmacyOutcome expected)
    {
        Store(Batch(expiresInDays: 1));   // expires 11 March; 18:00 UTC on 10 March is midnight in Dhaka
        _clock.Now = new DateTime(2026, 3, 10, utcHour, utcMinute, 0, DateTimeKind.Utc);
        Assert.Equal(expected, (await _service.DispenseAsync(Pharmacist, BatchId, 1)).Outcome);
    }

    [Fact]
    public async Task Dispense_reports_stock_sold_by_someone_else_in_the_meantime()
    {
        Store(Batch());
        _inventory.TryDispenseAsync(default!, default!, default, default, default).ReturnsForAnyArgs(false);
        Assert.Equal(PharmacyOutcome.Changed, (await _service.DispenseAsync(Pharmacist, BatchId, 1)).Outcome);
        await AssertNoNotification();
    }

    // ---------------------------------------------------------------- adjusting

    [Theory]
    [InlineData(-1, false), InlineData(0, true), InlineData(100_000, true), InlineData(100_001, false)]
    public async Task Adjust_checks_the_new_quantity(int quantity, bool accepted)
    {
        Store(Batch());
        Assert.Equal(accepted ? PharmacyOutcome.Success : PharmacyOutcome.Invalid,
            (await _service.AdjustQuantityAsync(Pharmacist, BatchId, 50, quantity)).Outcome);
    }

    [Fact]
    public async Task Adjust_reports_a_change_made_in_the_meantime()
    {
        Store(Batch());
        _inventory.SetQuantityAsync(default!, default!, default, default, default).ReturnsForAnyArgs(false);
        Assert.Equal(PharmacyOutcome.Changed, (await _service.AdjustQuantityAsync(Pharmacist, BatchId, 40, 60)).Outcome);
    }

    [Fact]
    public async Task Writing_off_an_expired_batch_is_allowed_and_sends_no_alert()
    {
        Store(Batch(expiresInDays: -1));
        SetTotal(5);
        Assert.True((await _service.AdjustQuantityAsync(Pharmacist, BatchId, 50, 0)).Succeeded);
        await AssertNoNotification();
    }

    // ---------------------------------------------------------------- low stock

    [Theory]
    [InlineData(21, false)]   // still above the limit
    [InlineData(20, true)]    // reaches it
    [InlineData(15, true)]    // passes it
    [InlineData(10, false)]   // was already at the limit before these 10 were sold
    public async Task Dispense_notifies_only_when_stock_becomes_low(int totalAfter, bool notified)
    {
        Store(Batch());
        SetLimit(20);
        SetTotal(totalAfter);
        await _service.DispenseAsync(Pharmacist, BatchId, 10);

        if (!notified) { await AssertNoNotification(); return; }
        foreach (var user in new[] { UserId, ColleagueId })
            await _notifications.Received(1).SendAsync(user, NotificationCategory.Pharmacy, InventoryService.LowStockTitle,
                $"Napa 500 mg: {totalAfter} left (limit 20).");
    }

    [Theory]
    [InlineData(40, true), InlineData(60, false)]
    public async Task Adjust_notifies_when_it_lowers_stock_to_the_limit(int newQuantity, bool notified)
    {
        Store(Batch(quantity: 50));
        SetLimit(newQuantity);
        SetTotal(newQuantity);
        await _service.AdjustQuantityAsync(Pharmacist, BatchId, 50, newQuantity);
        await _notifications.Received(notified ? 2 : 0).SendAsync(Arg.Any<string>(), NotificationCategory.Pharmacy, Arg.Any<string>(), Arg.Any<string>());
    }

    [Fact]
    public async Task Failed_notification_does_not_fail_the_sale()
    {
        Store(Batch());
        SetTotal(InventoryService.DefaultLowStockThreshold);
        _notifications.SendAsync(default!, default, default!, default!).ThrowsAsyncForAnyArgs(new TimeoutException());
        Assert.True((await _service.DispenseAsync(Pharmacist, BatchId, 5)).Succeeded);
    }

    [Theory]
    [InlineData(-1, false), InlineData(0, true), InlineData(100_000, true), InlineData(100_001, false)]
    public async Task Threshold_is_checked_and_saved_for_the_own_pharmacy(int threshold, bool accepted)
    {
        var result = await _service.SetLowStockThresholdAsync(Pharmacist, MedicineId, threshold);
        Assert.Equal(accepted ? PharmacyOutcome.Success : PharmacyOutcome.Invalid, result.Outcome);
        await _inventory.Received(accepted ? 1 : 0).SaveThresholdAsync(PharmacyId, MedicineId, threshold, Sample.Now);
    }

    [Fact]
    public async Task Threshold_needs_a_known_medicine() =>
        Assert.Equal(PharmacyOutcome.NotFound, (await _service.SetLowStockThresholdAsync(Pharmacist, Sample.UnknownId, 5)).Outcome);

    // ---------------------------------------------------------------- overview

    [Fact]
    public async Task Overview_separates_expired_stock_and_counts_only_usable_units()
    {
        _inventory.GetBatchesAsync(PharmacyId).Returns([Batch(100, 0), Batch(15, 1), Batch(5, 30)]);
        var line = Assert.Single((await _service.GetOverviewAsync(Pharmacist)).Value!.Lines);
        Assert.Equal((20, 100, InventoryService.DefaultLowStockThreshold, true), (line.UsableQuantity, line.ExpiredQuantity, line.LowStockThreshold, line.IsLow));
        Assert.Equal([true, false, false], line.Batches.Select(b => b.IsExpired));
    }

    [Fact]
    public async Task Overview_lists_low_stock_first_including_medicines_that_ran_out()
    {
        var other = new Medicine { Id = Sample.ItemId, NormalizedGenericName = "amoxicillin" };
        _medicines.GetByIdsAsync(default!).ReturnsForAnyArgs([other, _medicine]);
        SetLimit(5);   // paracetamol has a limit but no batches left
        var plenty = Batch(500);
        plenty.MedicineId = Sample.ItemId;
        _inventory.GetBatchesAsync(PharmacyId).Returns([plenty]);

        var overview = (await _service.GetOverviewAsync(Pharmacist)).Value!;

        Assert.Equal([MedicineId, Sample.ItemId], overview.Lines.Select(l => l.Medicine.Id));
        Assert.Equal(0, Assert.Single(overview.LowStock).UsableQuantity);
    }

    // ---------------------------------------------------------------- assignment

    [Fact]
    public async Task Admin_assigns_a_pharmacist_to_an_active_pharmacy()
    {
        _users.GetByIdAsync(UserId).Returns(new User { Id = UserId, Role = Role.Pharmacist });
        Assert.True((await _service.AssignPharmacistAsync(Admin, UserId, PharmacyId)).Succeeded);
        await _profiles.Received(1).AssignAsync(UserId, PharmacyId, Sample.Now);
    }

    [Fact]
    public async Task Admin_sees_every_pharmacist_with_their_pharmacy()
    {
        _users.SearchByRoleAsync(Role.Pharmacist, null, Arg.Any<int>())
            .Returns([new User { Id = UserId, Name = "Phil" }, new User { Id = ColleagueId, Name = "New" }]);
        _pharmacies.GetActiveAsync().Returns([_pharmacy]);
        var overview = (await _service.GetAssignmentsAsync(Admin)).Value!;
        Assert.Equal([PharmacyId, null], overview.Pharmacists.Select(p => p.PharmacyId));
        Assert.Equal(PharmacyId, Assert.Single(overview.Pharmacies).Id);
        Assert.Equal(PharmacyOutcome.AccessDenied, (await _service.GetAssignmentsAsync(Pharmacist)).Outcome);
    }

    [Fact]
    public async Task Assignment_is_refused_for_other_roles_users_and_pharmacies()
    {
        _users.GetByIdAsync(UserId).Returns(new User { Id = UserId, Role = Role.Pharmacist });
        _users.GetByIdAsync(Sample.PatientId).Returns(Sample.PatientUser());
        Assert.Equal(PharmacyOutcome.AccessDenied, (await _service.AssignPharmacistAsync(Pharmacist, UserId, PharmacyId)).Outcome);
        Assert.Equal(PharmacyOutcome.NotFound, (await _service.AssignPharmacistAsync(Admin, Sample.PatientId, PharmacyId)).Outcome);
        Assert.Equal(PharmacyOutcome.NotFound, (await _service.AssignPharmacistAsync(Admin, UserId, Sample.UnknownId)).Outcome);
        _pharmacy.IsActive = false;
        Assert.Equal(PharmacyOutcome.NotFound, (await _service.AssignPharmacistAsync(Admin, UserId, PharmacyId)).Outcome);
        await _profiles.DidNotReceiveWithAnyArgs().AssignAsync(default!, default!, default);
    }
}
