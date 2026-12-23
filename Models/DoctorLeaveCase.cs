using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

public enum DoctorLeaveCaseStatus { Pending, Rescheduled, Cancelled, Escalated, Dismissed }

/// <summary>F7: patient decision record for one appointment affected by a doctor's leave.</summary>
public sealed class DoctorLeaveCase
{
    [BsonId, BsonRepresentation(BsonType.ObjectId)] public string? Id { get; set; }
    [BsonElement("appointmentId"), BsonRepresentation(BsonType.ObjectId)] public string AppointmentId { get; set; } = string.Empty;
    [BsonElement("doctorId"), BsonRepresentation(BsonType.ObjectId)] public string DoctorId { get; set; } = string.Empty;
    [BsonElement("patientId"), BsonRepresentation(BsonType.ObjectId)] public string PatientId { get; set; } = string.Empty;
    [BsonElement("reason")] public string Reason { get; set; } = string.Empty;
    [BsonElement("originalStartUtc"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime OriginalStartUtc { get; set; }
    [BsonElement("createdAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime CreatedAt { get; set; }
    [BsonElement("deadlineUtc"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime DeadlineUtc { get; set; }
    [BsonElement("alternativeSlotIds")] public List<string> AlternativeSlotIds { get; set; } = [];
    [BsonElement("status"), BsonRepresentation(BsonType.String)] public DoctorLeaveCaseStatus Status { get; set; }
    [BsonElement("escalatedAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime? EscalatedAt { get; set; }
    [BsonElement("resolvedAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime? ResolvedAt { get; set; }
}
