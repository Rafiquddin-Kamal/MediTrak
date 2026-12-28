using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

/// <summary>
/// F15 – the low-stock limit one pharmacy chose for one medicine. Kept apart from the batches
/// because the limit applies to all of them together, and must survive when there are none left.
/// </summary>
public class StockSetting
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("pharmacyId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string PharmacyId { get; set; } = string.Empty;

    [BsonElement("medicineId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string MedicineId { get; set; } = string.Empty;

    [BsonElement("lowStockThreshold")]
    public int LowStockThreshold { get; set; }

    [BsonElement("updatedAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime UpdatedAt { get; set; }

    /// <summary>Business rule: stock is low when it reaches the limit, not only below it.</summary>
    /// <param name="usableQuantity">Total of the pharmacy's non-expired batches.</param>
    public bool IsLow(int usableQuantity) => usableQuantity <= LowStockThreshold;
}
