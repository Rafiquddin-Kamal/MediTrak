using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MediTrack.Tests.Services;

public class PharmacyOrderServiceTests
{
    private const string Napa = "64b0000000000000000000c1", Ace = "64b0000000000000000000c2";
    private const string PharmacyId = "64b0000000000000000000b1", OrderId = "64b0000000000000000000d1", Code = "ABCDE-23456";

    private readonly IInventoryService _stock = Substitute.For<IInventoryService>();
    private readonly IInventoryRepository _inventory = Substitute.For<IInventoryRepository>();
    private readonly IPrescriptionRepository _prescriptions = Substitute.For<IPrescriptionRepository>();
    private readonly IMedicineRepository _medicines = Substitute.For<IMedicineRepository>();
    private readonly IPharmacyOrderRepository _orders = Substitute.For<IPharmacyOrderRepository>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly RecordActor _pharmacist = Sample.ActorWith(Role.Pharmacist);
    private readonly PharmacyOrderService _service;
    private readonly Prescription _prescription = new()
    {
        Id = "64b0000000000000000000f1", PatientId = Sample.PatientId, PatientName = "Pat One", VerificationCode = Code, DispensedTotal = 4,
        Items = [new PrescriptionItem { MedicineId = Napa, GenericName = "Paracetamol", BrandName = "Napa", Strength = "500 mg", Quantity = 10, Dispensed = 4 }]
    };

    public PharmacyOrderServiceTests()
    {
        _service = new PharmacyOrderService(_stock, _inventory, _prescriptions, _medicines, _orders, _notifications,
            new FixedClock(Sample.Now), new ClinicTime("Asia/Dhaka"), NullLogger<PharmacyOrderService>.Instance);
        _stock.GetOwnPharmacyAsync(default!).ReturnsForAnyArgs(PharmacyResult<Pharmacy>.Ok(new Pharmacy { Id = PharmacyId, Name = "Demo" }));
        _prescriptions.GetByCodeAsync(Code).Returns(_prescription);
        _medicines.GetEquivalentsAsync(default!, default!, default).ReturnsForAnyArgs(
            [new Medicine { Id = Napa, BrandName = "Napa", Strength = "500 mg" }, new Medicine { Id = Ace, BrandName = "Ace", Strength = "500 mg" }]);
        _orders.FillAsync(default!, default).ReturnsForAnyArgs(OrderWriteResult.Saved);
        _orders.SetStatusAsync(default!, default!, default, default, default).ReturnsForAnyArgs(OrderWriteResult.Saved);
        _orders.CancelAsync(default!, default).ReturnsForAnyArgs(OrderWriteResult.Saved);
        Usable((Napa, 50), (Ace, 50));
    }

    private void Usable(params (string Id, int Units)[] stock) =>
        _inventory.GetUsableTotalsAsync(PharmacyId, Arg.Any<DateOnly>()).Returns(stock.ToDictionary(s => s.Id, s => s.Units));

    private Task<PharmacyResult<PharmacyOrder>> Fill(int quantity, string medicine = Napa, string code = Code) =>
        _service.FillAsync(_pharmacist, code, [new FillLine(Napa, medicine, quantity)]);

    private Task AssertNothingFilled() => _orders.DidNotReceiveWithAnyArgs().FillAsync(default!, default);

    [Fact]
    public async Task Pharmacist_without_a_pharmacy_and_other_roles_are_refused()
    {
        _stock.GetOwnPharmacyAsync(default!).ReturnsForAnyArgs(PharmacyResult<Pharmacy>.Fail(PharmacyOutcome.NotAssigned, "no"));
        Assert.Equal(PharmacyOutcome.NotAssigned, (await _service.VerifyAsync(_pharmacist, Code)).Outcome);
        Assert.Equal(PharmacyOutcome.NotAssigned, (await Fill(1)).Outcome);
        Assert.Equal(PharmacyOutcome.NotAssigned, (await _service.SetStatusAsync(_pharmacist, OrderId, PharmacyOrderStatus.Ready)).Outcome);
        Assert.Equal(PharmacyOutcome.NotAssigned, (await _service.GetOrdersAsync(_pharmacist)).Outcome);
        Assert.Equal(PharmacyOutcome.AccessDenied, (await _service.GetMineAsync(_pharmacist)).Outcome);
        await AssertNothingFilled();
    }

    [Theory]
    [InlineData("WRONG-CODE1"), InlineData(""), InlineData(null)]
    public async Task Wrong_code_is_refused(string? code)
    {
        Assert.Equal(PharmacyOutcome.NotFound, (await _service.VerifyAsync(_pharmacist, code)).Outcome);
        Assert.Equal(PharmacyOutcome.NotFound, (await Fill(1, code: code!)).Outcome);
        await AssertNothingFilled();
    }

    [Fact]
    public async Task Code_of_a_replaced_version_is_refused()
    {
        _prescription.IsLatest = false;
        Assert.Equal(PharmacyOutcome.Changed, (await Fill(1)).Outcome);
        await AssertNothingFilled();
    }

    [Fact]
    public async Task Part_can_be_filled_and_patient_and_stock_alert_follow()
    {
        var order = (await Fill(5, code: "abcde 23456")).Value!;
        Assert.Equal((PharmacyId, Sample.PatientId, 5, PharmacyOrderStatus.Preparing), (order.PharmacyId, order.PatientId, order.Items[0].Quantity, order.Status));
        await _orders.Received(1).FillAsync(order, new DateOnly(2026, 3, 10));
        await _stock.Received(1).NotifyIfStockBecameLowAsync(PharmacyId, Napa, 5);
        await _notifications.Received(1).SendAsync(Sample.PatientId, NotificationCategory.Pharmacy, "Order received", Arg.Any<string>(), Arg.Any<string?>());
    }

    [Theory]
    [InlineData(0, PharmacyOutcome.Invalid), InlineData(-1, PharmacyOutcome.Invalid), InlineData(7, PharmacyOutcome.Invalid)]
    public async Task Nothing_negative_or_more_than_open_is_refused(int quantity, PharmacyOutcome expected)
    {
        Assert.Equal(expected, (await Fill(quantity)).Outcome);
        await AssertNothingFilled();
    }

    [Fact]
    public async Task Same_medicine_on_two_lines_cannot_bypass_the_limit()
    {
        Assert.Equal(PharmacyOutcome.Invalid, (await _service.FillAsync(_pharmacist, Code, [new(Napa, Napa, 4), new(Napa, Napa, 4)])).Outcome);
        await AssertNothingFilled();
    }

    [Fact]
    public async Task Substitute_is_allowed_only_when_the_brand_is_out_of_stock()
    {
        Assert.Equal(PharmacyOutcome.InsufficientStock, (await Fill(1, Ace)).Outcome);
        await AssertNothingFilled();
        Usable((Ace, 3));
        Assert.Equal(PharmacyOutcome.InsufficientStock, (await Fill(4, Ace)).Outcome);
        Assert.Equal("Ace 500 mg", (await Fill(3, Ace)).Value!.Items[0].MedicineName);
        Assert.Equal(PharmacyOutcome.InsufficientStock, (await Fill(1, Sample.UnknownId)).Outcome);
    }

    [Theory]
    [InlineData(OrderWriteResult.InsufficientStock, PharmacyOutcome.InsufficientStock), InlineData(OrderWriteResult.Changed, PharmacyOutcome.Changed)]
    [InlineData(OrderWriteResult.TransactionsUnsupported, PharmacyOutcome.DatabaseUnavailable)]
    public async Task Failed_transaction_is_reported_and_nobody_is_notified(OrderWriteResult written, PharmacyOutcome expected)
    {
        _orders.FillAsync(default!, default).ReturnsForAnyArgs(written);
        Assert.Equal(expected, (await Fill(1)).Outcome);
        await _notifications.DidNotReceiveWithAnyArgs().SendAsync(default!, default, default!, default!);
    }

    [Fact]
    public async Task Failed_notification_does_not_undo_the_order()
    {
        _notifications.SendAsync(default!, default, default!, default!, default).ThrowsAsyncForAnyArgs(new InvalidOperationException());
        Assert.True((await Fill(1)).Succeeded);
    }

    [Fact]
    public async Task Order_status_moves_forward_or_is_cancelled_through_the_restocking_path()
    {
        _orders.GetAsync(OrderId, PharmacyId).Returns(_ => new PharmacyOrder { Id = OrderId, PharmacyId = PharmacyId, PatientId = Sample.PatientId });
        Assert.Equal(PharmacyOutcome.Changed, (await _service.SetStatusAsync(_pharmacist, OrderId, PharmacyOrderStatus.Collected)).Outcome);
        Assert.Equal(PharmacyOrderStatus.Ready, (await _service.SetStatusAsync(_pharmacist, OrderId, PharmacyOrderStatus.Ready)).Value!.Status);
        await _orders.DidNotReceiveWithAnyArgs().CancelAsync(default!, default);
        Assert.True((await _service.SetStatusAsync(_pharmacist, OrderId, PharmacyOrderStatus.Cancelled)).Succeeded);
        await _orders.ReceivedWithAnyArgs(1).CancelAsync(default!, default);
        await _orders.ReceivedWithAnyArgs(1).SetStatusAsync(default!, default!, default, default, default);
        foreach (var id in new[] { Sample.UnknownId, "bad-id" })
            Assert.Equal(PharmacyOutcome.NotFound, (await _service.SetStatusAsync(_pharmacist, id, PharmacyOrderStatus.Ready)).Outcome);
    }
}
