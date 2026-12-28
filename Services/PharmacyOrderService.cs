using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;

namespace MediTrack.Web.Services;

/// <summary>How many units of which medicine the pharmacist hands out for one prescribed medicine.</summary>
public record FillLine(string PrescribedMedicineId, string MedicineId, int Quantity);

/// <summary>One prescribed medicine and what this pharmacy can hand out for it.</summary>
public record FillItem(PrescriptionItem Item, IReadOnlyList<DispenseOption> Options);

public record FillOverview(Pharmacy Pharmacy, Prescription Prescription, IReadOnlyList<FillItem> Items);

public record PharmacyOrders(Pharmacy Pharmacy, IReadOnlyList<PharmacyOrder> Orders);

/// <summary>F19 – Pharmacy Fulfilment &amp; Order Tracking.</summary>
public interface IPharmacyOrderService
{
    /// <summary>Opens a prescription by the code the patient shows.</summary>
    Task<PharmacyResult<FillOverview>> VerifyAsync(RecordActor actor, string? verificationCode);

    /// <summary>Hands out all or part of what is open. Lines with quantity 0 are left out.</summary>
    Task<PharmacyResult<PharmacyOrder>> FillAsync(RecordActor actor, string? verificationCode, IReadOnlyList<FillLine> lines);

    Task<PharmacyResult<PharmacyOrder>> SetStatusAsync(RecordActor actor, string orderId, PharmacyOrderStatus status);

    /// <summary>The pharmacist's own pharmacy's latest orders.</summary>
    Task<PharmacyResult<PharmacyOrders>> GetOrdersAsync(RecordActor actor);

    /// <summary>The patient's own orders.</summary>
    Task<PharmacyResult<IReadOnlyList<PharmacyOrder>>> GetMineAsync(RecordActor actor);
}

/// <summary>
/// F19 business rules:
///  - a pharmacist fills only for the active pharmacy they are assigned to, and only with the prescription's code;
///  - only the latest version can be filled; the code of a replaced version is refused with the reason;
///  - a prescription can be filled in parts, by different pharmacies, but never beyond the prescribed quantity;
///  - a substitute is allowed only under the F16 rule (MedicineSubstitution);
///  - units come from the batches that expire first; stock, prescription and order change together or not at all;
///  - an order moves Preparing → Ready → Collected; cancelling before collection puts the units back;
///  - the patient is told about each step.
/// </summary>
public class PharmacyOrderService : IPharmacyOrderService
{
    public const int OrderListLimit = 100;

    private readonly IInventoryService _stock;
    private readonly IInventoryRepository _inventory;
    private readonly IPrescriptionRepository _prescriptions;
    private readonly IMedicineRepository _medicines;
    private readonly IPharmacyOrderRepository _orders;
    private readonly INotificationService _notifications;
    private readonly TimeProvider _time;
    private readonly ClinicTime _clinicTime;
    private readonly ILogger<PharmacyOrderService> _logger;

    public PharmacyOrderService(IInventoryService stock, IInventoryRepository inventory, IPrescriptionRepository prescriptions,
        IMedicineRepository medicines, IPharmacyOrderRepository orders, INotificationService notifications,
        TimeProvider time, ClinicTime clinicTime, ILogger<PharmacyOrderService> logger)
    {
        _stock = stock;
        _inventory = inventory;
        _prescriptions = prescriptions;
        _medicines = medicines;
        _orders = orders;
        _notifications = notifications;
        _time = time;
        _clinicTime = clinicTime;
        _logger = logger;
    }

    private DateTime UtcNow => _time.GetUtcNow().UtcDateTime;
    private DateOnly ClinicToday => DateOnly.FromDateTime(_clinicTime.ToLocal(UtcNow));

    public async Task<PharmacyResult<FillOverview>> VerifyAsync(RecordActor actor, string? verificationCode)
    {
        var own = await _stock.GetOwnPharmacyAsync(actor);
        if (!own.Succeeded) return Fail<FillOverview>(own.Outcome, own.Message!);

        var code = Prescription.NormalizeCode(verificationCode);
        var prescription = code.Length == 0 ? null : await _prescriptions.GetByCodeAsync(code);
        if (prescription is null)
            return Fail<FillOverview>(PharmacyOutcome.NotFound, "No prescription has this code. Check it with the patient.");
        if (!prescription.IsLatest)
            return Fail<FillOverview>(PharmacyOutcome.Changed, "The doctor replaced this prescription. Ask the patient for the new code.");

        var equivalents = await MedicineSubstitution.GetEquivalentsAsync(_medicines, prescription.Items);
        var usable = await _inventory.GetUsableTotalsAsync(own.Value!.Id!, ClinicToday);
        return PharmacyResult<FillOverview>.Ok(new FillOverview(own.Value, prescription,
            prescription.Items.Select(i => new FillItem(i, MedicineSubstitution.Options(i, equivalents[i.MedicineId], usable))).ToList()));
    }

    public async Task<PharmacyResult<PharmacyOrder>> FillAsync(RecordActor actor, string? verificationCode, IReadOnlyList<FillLine> lines)
    {
        var verified = await VerifyAsync(actor, verificationCode);
        if (!verified.Succeeded) return Fail<PharmacyOrder>(verified.Outcome, verified.Message!);
        var (pharmacy, prescription, items) = verified.Value!;

        if (lines.Any(l => l.Quantity < 0))
            return Fail<PharmacyOrder>(PharmacyOutcome.Invalid, "A quantity cannot be negative.");
        var chosen = lines.Where(l => l.Quantity > 0).ToList();
        if (chosen.Count == 0)
            return Fail<PharmacyOrder>(PharmacyOutcome.Invalid, "Enter the quantity of at least one medicine.");
        if (chosen.DistinctBy(l => l.PrescribedMedicineId).Count() != chosen.Count)
            return Fail<PharmacyOrder>(PharmacyOutcome.Invalid, "Each prescribed medicine can be filled once per order.");

        var orderItems = new List<OrderItem>();
        foreach (var line in chosen)
        {
            var item = items.FirstOrDefault(i => i.Item.MedicineId == line.PrescribedMedicineId);
            if (item is null)
                return Fail<PharmacyOrder>(PharmacyOutcome.Invalid, "This medicine is not on the prescription.");
            if (line.Quantity > item.Item.Remaining)
                return Fail<PharmacyOrder>(PharmacyOutcome.Invalid, $"Only {item.Item.Remaining} of {item.Item.DisplayName} can still be filled.");
            var option = item.Options.FirstOrDefault(o => o.MedicineId == line.MedicineId);
            if (option is null || option.Available < line.Quantity)
                return Fail<PharmacyOrder>(PharmacyOutcome.InsufficientStock,
                    option is null ? $"{item.Item.DisplayName}: the chosen medicine is not available here." : $"Only {option.Available} of {option.Name} in stock.");
            orderItems.Add(new OrderItem
            {
                PrescribedMedicineId = line.PrescribedMedicineId, MedicineId = option.MedicineId, MedicineName = option.Name, Quantity = line.Quantity
            });
        }

        var order = new PharmacyOrder
        {
            Id = ObjectId.GenerateNewId().ToString(),
            PrescriptionId = prescription.Id!,
            PharmacyId = pharmacy.Id!,
            PharmacyName = pharmacy.Name,
            PatientId = prescription.PatientId,
            PatientName = prescription.PatientName,
            Items = orderItems,
            FilledByUserId = actor.Id,
            FilledByName = actor.Name,
            CreatedAt = UtcNow
        };

        // The checks above give clear messages. The transaction repeats them, so simultaneous fills stay correct.
        var written = await _orders.FillAsync(order, ClinicToday);
        if (written != OrderWriteResult.Saved) return WriteProblem(written);

        foreach (var item in order.Items)
            await _stock.NotifyIfStockBecameLowAsync(order.PharmacyId, item.MedicineId, item.Quantity);
        await NotifyPatientAsync(order);
        return PharmacyResult<PharmacyOrder>.Ok(order);
    }

    public async Task<PharmacyResult<PharmacyOrder>> SetStatusAsync(RecordActor actor, string orderId, PharmacyOrderStatus status)
    {
        var own = await _stock.GetOwnPharmacyAsync(actor);
        if (!own.Succeeded) return Fail<PharmacyOrder>(own.Outcome, own.Message!);

        var order = ObjectId.TryParse(orderId, out _) ? await _orders.GetAsync(orderId, own.Value!.Id!) : null;
        if (order is null)
            return Fail<PharmacyOrder>(PharmacyOutcome.NotFound, "Order not found in your pharmacy.");
        if (!PharmacyOrder.CanMove(order.Status, status))
            return Fail<PharmacyOrder>(PharmacyOutcome.Changed, $"This order is {order.Status} and cannot become {status}.");

        var written = status == PharmacyOrderStatus.Cancelled
            ? await _orders.CancelAsync(order, UtcNow)
            : await _orders.SetStatusAsync(orderId, order.PharmacyId, order.Status, status, UtcNow);
        if (written != OrderWriteResult.Saved) return WriteProblem(written);

        order.Status = status;
        await NotifyPatientAsync(order);
        return PharmacyResult<PharmacyOrder>.Ok(order);
    }

    public async Task<PharmacyResult<PharmacyOrders>> GetOrdersAsync(RecordActor actor)
    {
        var own = await _stock.GetOwnPharmacyAsync(actor);
        return own.Succeeded
            ? PharmacyResult<PharmacyOrders>.Ok(new PharmacyOrders(own.Value!, await _orders.GetByPharmacyAsync(own.Value!.Id!, OrderListLimit)))
            : Fail<PharmacyOrders>(own.Outcome, own.Message!);
    }

    public async Task<PharmacyResult<IReadOnlyList<PharmacyOrder>>> GetMineAsync(RecordActor actor) =>
        actor.Role == Role.Patient
            ? PharmacyResult<IReadOnlyList<PharmacyOrder>>.Ok(await _orders.GetByPatientAsync(actor.Id, OrderListLimit))
            : Fail<IReadOnlyList<PharmacyOrder>>(PharmacyOutcome.AccessDenied, "Only patients have their own orders.");

    private static PharmacyResult<PharmacyOrder> WriteProblem(OrderWriteResult written) => written switch
    {
        OrderWriteResult.InsufficientStock => Fail<PharmacyOrder>(PharmacyOutcome.InsufficientStock, "The stock changed a moment ago. Check what is left and try again."),
        OrderWriteResult.TransactionsUnsupported => Fail<PharmacyOrder>(PharmacyOutcome.DatabaseUnavailable,
            "Filling prescriptions needs MongoDB transactions, which require a replica set (see README section 2)."),
        _ => Fail<PharmacyOrder>(PharmacyOutcome.Changed, "This was changed a moment ago. Check it and try again.")
    };

    /// <summary>The change is already saved, so a failure here is only logged.</summary>
    private async Task NotifyPatientAsync(PharmacyOrder order)
    {
        var (title, message) = order.Status switch
        {
            PharmacyOrderStatus.Preparing => ("Order received", $"{order.PharmacyName} is preparing your medicines."),
            PharmacyOrderStatus.Ready => ("Order ready", $"Your medicines are ready at {order.PharmacyName}."),
            PharmacyOrderStatus.Collected => ("Order collected", $"You collected your medicines from {order.PharmacyName}."),
            _ => ("Order cancelled", $"{order.PharmacyName} cancelled your order. The prescription can be filled again.")
        };
        try
        {
            await _notifications.SendAsync(order.PatientId, NotificationCategory.Pharmacy, title, message, "/PharmacyOrder/Mine");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not notify the patient about order {OrderId}.", order.Id);
        }
    }

    private static PharmacyResult<T> Fail<T>(PharmacyOutcome outcome, string message) => PharmacyResult<T>.Fail(outcome, message);
}
