using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

/// <summary>
/// F15 – one delivered batch of a medicine in one pharmacy. The same medicine can have several
/// batches with different expiry dates; F19 dispenses the earliest expiry first.
/// </summary>
public class InventoryBatch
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

    /// <summary>Printed by the manufacturer. Stored trimmed and upper-case (see NormalizeBatchNumber).</summary>
    [BsonElement("batchNumber")]
    public string BatchNumber { get; set; } = string.Empty;

    /// <summary>Units left (tablets, bottles...). Never below zero.</summary>
    [BsonElement("quantity")]
    public int Quantity { get; set; }

    /// <summary>A calendar date, stored as UTC midnight of that date. Not a moment in time: never convert it with ClinicTime.</summary>
    [BsonElement("expiryDate")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime ExpiryDate { get; set; }

    [BsonElement("createdAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CreatedAt { get; set; }

    [BsonElement("updatedAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    [BsonIgnoreIfNull]
    public DateTime? UpdatedAt { get; set; }

    /// <summary>Business rule: a batch is already expired on its expiry date.</summary>
    /// <param name="clinicToday">Today's date in Dhaka, not the UTC date.</param>
    public bool IsExpired(DateOnly clinicToday) => DateOnly.FromDateTime(ExpiryDate) <= clinicToday;

    /// <summary>Business rule: never dispense from an expired batch, or more than it holds.</summary>
    public bool CanDispense(int quantity, DateOnly clinicToday) =>
        quantity > 0 && quantity <= Quantity && !IsExpired(clinicToday);

    public static string NormalizeBatchNumber(string batchNumber) => batchNumber.Trim().ToUpperInvariant();
}
