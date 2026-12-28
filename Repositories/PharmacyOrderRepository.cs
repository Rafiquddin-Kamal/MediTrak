using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Driver;
using MongoDB.Driver.Linq;

namespace MediTrack.Web.Repositories;

/// <summary>F19 – all MongoDB queries for pharmacy orders, including the transactions that keep stock, prescription and order in step.</summary>
public class PharmacyOrderRepository : IPharmacyOrderRepository
{
    private const int IllegalOperationCode = 20;
    private readonly IMongoClient _client;
    private readonly IMongoCollection<PharmacyOrder> _orders;
    private readonly IMongoCollection<Prescription> _prescriptions;
    private readonly IMongoCollection<InventoryBatch> _batches;

    public PharmacyOrderRepository(MongoDbContext context)
    {
        _client = context.Client;
        _orders = context.PharmacyOrders;
        _prescriptions = context.Prescriptions;
        _batches = context.InventoryBatches;
    }

    public Task<OrderWriteResult> FillAsync(PharmacyOrder order, DateOnly clinicToday) => InTransactionAsync(async (s, ct) =>
    {
        var today = InventoryRepository.StoredDate(clinicToday);
        var prescription = await _prescriptions.Find(s, p => p.Id == order.PrescriptionId && p.IsLatest).FirstOrDefaultAsync(ct)
                           ?? throw new AbortException(OrderWriteResult.Changed);

        foreach (var item in order.Items)
        {
            var prescribed = prescription.Items.FirstOrDefault(i => i.MedicineId == item.PrescribedMedicineId)
                             ?? throw new AbortException(OrderWriteResult.Changed);

            // Counted on the prescription only while enough is still open, so it can never be overfilled.
            var highestBefore = prescribed.Quantity - item.Quantity;
            var counted = await _prescriptions.UpdateOneAsync(s,
                Builders<Prescription>.Filter.Where(p => p.Id == order.PrescriptionId && p.IsLatest) &
                Builders<Prescription>.Filter.ElemMatch(p => p.Items,
                    i => i.MedicineId == item.PrescribedMedicineId && i.Dispensed <= highestBefore),
                Builders<Prescription>.Update
                    .Inc(p => p.Items.FirstMatchingElement().Dispensed, item.Quantity)
                    .Inc(p => p.DispensedTotal, item.Quantity),
                cancellationToken: ct);
            if (counted.ModifiedCount != 1) throw new AbortException(OrderWriteResult.Changed);

            item.Batches = await TakeFromBatchesAsync(s, order, item, today, ct);
        }

        await _orders.InsertOneAsync(s, order, cancellationToken: ct);
        return OrderWriteResult.Saved;
    });

    /// <summary>Earliest expiry first, spread over as many batches as needed.</summary>
    private async Task<List<BatchAllocation>> TakeFromBatchesAsync(IClientSessionHandle s, PharmacyOrder order, OrderItem item, DateTime today, CancellationToken ct)
    {
        var batches = await _batches
            .Find(s, b => b.PharmacyId == order.PharmacyId && b.MedicineId == item.MedicineId && b.ExpiryDate > today && b.Quantity > 0)
            .SortBy(b => b.ExpiryDate).ThenBy(b => b.BatchNumber).ToListAsync(ct);

        var taken = new List<BatchAllocation>();
        var open = item.Quantity;
        foreach (var batch in batches)
        {
            if (open == 0) break;
            var units = Math.Min(open, batch.Quantity);
            // The condition is repeated in the update; a simultaneous sale makes MongoDB retry the whole transaction.
            var deducted = await _batches.UpdateOneAsync(s, b => b.Id == batch.Id && b.Quantity >= units && b.ExpiryDate > today,
                Builders<InventoryBatch>.Update.Inc(b => b.Quantity, -units).Set(b => b.UpdatedAt, order.CreatedAt), cancellationToken: ct);
            if (deducted.ModifiedCount != 1) throw new AbortException(OrderWriteResult.InsufficientStock);
            taken.Add(new BatchAllocation { BatchId = batch.Id!, BatchNumber = batch.BatchNumber, Quantity = units });
            open -= units;
        }
        return open == 0 ? taken : throw new AbortException(OrderWriteResult.InsufficientStock);
    }

    public async Task<OrderWriteResult> SetStatusAsync(string orderId, string pharmacyId, PharmacyOrderStatus from, PharmacyOrderStatus to, DateTime nowUtc)
    {
        var result = await _orders.UpdateOneAsync(o => o.Id == orderId && o.PharmacyId == pharmacyId && o.Status == from,
            Builders<PharmacyOrder>.Update.Set(o => o.Status, to).Set(o => o.UpdatedAt, nowUtc));
        return result.ModifiedCount == 1 ? OrderWriteResult.Saved : OrderWriteResult.Changed;
    }

    public Task<OrderWriteResult> CancelAsync(PharmacyOrder order, DateTime nowUtc) => InTransactionAsync(async (s, ct) =>
    {
        // Conditional on the status that was read, so an order is never put back twice.
        var cancelled = await _orders.UpdateOneAsync(s, o => o.Id == order.Id && o.PharmacyId == order.PharmacyId && o.Status == order.Status,
            Builders<PharmacyOrder>.Update.Set(o => o.Status, PharmacyOrderStatus.Cancelled).Set(o => o.UpdatedAt, nowUtc), cancellationToken: ct);
        if (cancelled.ModifiedCount != 1) throw new AbortException(OrderWriteResult.Changed);

        foreach (var item in order.Items)
        {
            foreach (var batch in item.Batches)
                await _batches.UpdateOneAsync(s, b => b.Id == batch.BatchId,
                    Builders<InventoryBatch>.Update.Inc(b => b.Quantity, batch.Quantity).Set(b => b.UpdatedAt, nowUtc), cancellationToken: ct);

            await _prescriptions.UpdateOneAsync(s,
                Builders<Prescription>.Filter.Eq(p => p.Id, order.PrescriptionId) &
                Builders<Prescription>.Filter.ElemMatch(p => p.Items, i => i.MedicineId == item.PrescribedMedicineId),
                Builders<Prescription>.Update
                    .Inc(p => p.Items.FirstMatchingElement().Dispensed, -item.Quantity)
                    .Inc(p => p.DispensedTotal, -item.Quantity),
                cancellationToken: ct);
        }
        return OrderWriteResult.Saved;
    });

    public async Task<PharmacyOrder?> GetAsync(string orderId, string pharmacyId) =>
        await _orders.Find(o => o.Id == orderId && o.PharmacyId == pharmacyId).FirstOrDefaultAsync();

    public Task<List<PharmacyOrder>> GetByPharmacyAsync(string pharmacyId, int limit) =>
        _orders.Find(o => o.PharmacyId == pharmacyId).SortByDescending(o => o.CreatedAt).Limit(limit).ToListAsync();

    public Task<List<PharmacyOrder>> GetByPatientAsync(string patientId, int limit) =>
        _orders.Find(o => o.PatientId == patientId).SortByDescending(o => o.CreatedAt).Limit(limit).ToListAsync();

    /// <summary>Commits if the work returns, rolls everything back if it throws. Write conflicts are retried by the driver.</summary>
    private async Task<OrderWriteResult> InTransactionAsync(Func<IClientSessionHandle, CancellationToken, Task<OrderWriteResult>> work)
    {
        try
        {
            using var session = await _client.StartSessionAsync();
            return await session.WithTransactionAsync(work);
        }
        catch (AbortException ex) { return ex.Result; }
        catch (MongoCommandException ex) when (ex.Code == IllegalOperationCode) { return OrderWriteResult.TransactionsUnsupported; }
        catch (NotSupportedException) { return OrderWriteResult.TransactionsUnsupported; }
    }

    /// <summary>Thrown inside a transaction to roll it back.</summary>
    private sealed class AbortException(OrderWriteResult result) : Exception
    {
        public OrderWriteResult Result { get; } = result;
    }
}
