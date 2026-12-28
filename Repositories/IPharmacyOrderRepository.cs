using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public enum OrderWriteResult
{
    Saved,
    InsufficientStock,
    /// <summary>The prescription or order changed first: replaced, filled by someone else, or already moved on.</summary>
    Changed,
    TransactionsUnsupported
}

public interface IPharmacyOrderRepository
{
    /// <summary>
    /// In one transaction: checks that the prescription is still the latest version and needs these units, takes them
    /// from the pharmacy's batches (earliest expiry first), records them on the prescription and saves the order.
    /// If any step fails, nothing is changed. Fills in the Batches of each order item.
    /// </summary>
    Task<OrderWriteResult> FillAsync(PharmacyOrder order, DateOnly clinicToday);

    /// <summary>Moves the order on, only if it still has the status the pharmacist saw.</summary>
    Task<OrderWriteResult> SetStatusAsync(string orderId, string pharmacyId, PharmacyOrderStatus from, PharmacyOrderStatus to, DateTime nowUtc);

    /// <summary>In one transaction: cancels the order, puts the units back in their batches and makes them fillable again.</summary>
    Task<OrderWriteResult> CancelAsync(PharmacyOrder order, DateTime nowUtc);

    /// <summary>Null if the order does not exist or belongs to another pharmacy.</summary>
    Task<PharmacyOrder?> GetAsync(string orderId, string pharmacyId);

    Task<List<PharmacyOrder>> GetByPharmacyAsync(string pharmacyId, int limit);

    Task<List<PharmacyOrder>> GetByPatientAsync(string patientId, int limit);
}
