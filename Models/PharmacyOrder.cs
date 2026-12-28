using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

public enum PharmacyOrderStatus
{
    Preparing,
    Ready,
    Collected,
    Cancelled
}

/// <summary>F19 – what one pharmacy hands out for a prescription in one go. A partly filled prescription can have several orders.</summary>
public class PharmacyOrder
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("prescriptionId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string PrescriptionId { get; set; } = string.Empty;

    [BsonElement("pharmacyId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string PharmacyId { get; set; } = string.Empty;

    [BsonElement("pharmacyName")]
    public string PharmacyName { get; set; } = string.Empty;

    [BsonElement("patientId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string PatientId { get; set; } = string.Empty;

    [BsonElement("patientName")]
    public string PatientName { get; set; } = string.Empty;

    [BsonElement("status")]
    [BsonRepresentation(BsonType.String)]
    public PharmacyOrderStatus Status { get; set; } = PharmacyOrderStatus.Preparing;

    [BsonElement("items")]
    public List<OrderItem> Items { get; set; } = [];

    [BsonElement("filledByUserId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string FilledByUserId { get; set; } = string.Empty;

    [BsonElement("filledByName")]
    public string FilledByName { get; set; } = string.Empty;

    [BsonElement("createdAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CreatedAt { get; set; }

    [BsonElement("updatedAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    [BsonIgnoreIfNull]
    public DateTime? UpdatedAt { get; set; }

    /// <summary>Business rule: Preparing → Ready → Collected, and an order can be cancelled until it is collected.</summary>
    public static bool CanMove(PharmacyOrderStatus from, PharmacyOrderStatus to) => (from, to) switch
    {
        (PharmacyOrderStatus.Preparing, PharmacyOrderStatus.Ready) => true,
        (PharmacyOrderStatus.Ready, PharmacyOrderStatus.Collected) => true,
        (PharmacyOrderStatus.Preparing or PharmacyOrderStatus.Ready, PharmacyOrderStatus.Cancelled) => true,
        _ => false
    };
}

public class OrderItem
{
    /// <summary>The medicine on the prescription.</summary>
    [BsonElement("prescribedMedicineId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string PrescribedMedicineId { get; set; } = string.Empty;

    /// <summary>The medicine handed out: the same one, or another brand of the same generic, strength and form.</summary>
    [BsonElement("medicineId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string MedicineId { get; set; } = string.Empty;

    [BsonElement("medicineName")]
    public string MedicineName { get; set; } = string.Empty;

    [BsonElement("quantity")]
    public int Quantity { get; set; }

    /// <summary>Which batches the units came from, so a cancelled order can be put back exactly.</summary>
    [BsonElement("batches")]
    public List<BatchAllocation> Batches { get; set; } = [];
}

public class BatchAllocation
{
    [BsonElement("batchId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string BatchId { get; set; } = string.Empty;

    [BsonElement("batchNumber")]
    public string BatchNumber { get; set; } = string.Empty;

    [BsonElement("quantity")]
    public int Quantity { get; set; }
}
