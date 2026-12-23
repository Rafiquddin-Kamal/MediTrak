using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

/// <summary>F7: persisted doctor unavailability window; future slot generation must never publish overlapping slots.</summary>
public sealed class DoctorLeavePeriod
{
    [BsonId, BsonRepresentation(BsonType.ObjectId)] public string? Id { get; set; }
    [BsonElement("doctorId"), BsonRepresentation(BsonType.ObjectId)] public string DoctorId { get; set; } = string.Empty;
    [BsonElement("startUtc"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime StartUtc { get; set; }
    [BsonElement("endUtc"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime EndUtc { get; set; }
    [BsonElement("reason")] public string Reason { get; set; } = string.Empty;
    [BsonElement("createdAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime CreatedAt { get; set; }
}
