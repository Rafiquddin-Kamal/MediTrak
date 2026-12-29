using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

/// <summary>F13 – a patient's review of one completed appointment. It is never edited; an admin can hide and restore it.</summary>
public sealed class Feedback
{
    [BsonId, BsonRepresentation(BsonType.ObjectId)] public string? Id { get; set; }
    [BsonElement("appointmentId"), BsonRepresentation(BsonType.ObjectId)] public string AppointmentId { get; set; } = string.Empty;
    [BsonElement("patientId"), BsonRepresentation(BsonType.ObjectId)] public string PatientId { get; set; } = string.Empty;
    /// <summary>Shown to admins only.</summary>
    [BsonElement("patientName")] public string PatientName { get; set; } = string.Empty;
    [BsonElement("doctorId"), BsonRepresentation(BsonType.ObjectId)] public string DoctorId { get; set; } = string.Empty;
    [BsonElement("doctorName")] public string DoctorName { get; set; } = string.Empty;
    /// <summary>1 (worst) to 5 (best).</summary>
    [BsonElement("rating")] public int Rating { get; set; }
    [BsonElement("comment"), BsonIgnoreIfNull] public string? Comment { get; set; }
    [BsonElement("createdAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime CreatedAt { get; set; }

    /// <summary>A hidden review is shown to admins only and does not count towards the average.</summary>
    [BsonElement("isHidden")] public bool IsHidden { get; set; }
    /// <summary>The reason of the last time it was hidden; kept after restoring.</summary>
    [BsonElement("hiddenReason"), BsonIgnoreIfNull] public string? HiddenReason { get; set; }
    [BsonElement("moderatedByUserId"), BsonRepresentation(BsonType.ObjectId), BsonIgnoreIfNull] public string? ModeratedByUserId { get; set; }
    [BsonElement("moderatedByName"), BsonIgnoreIfNull] public string? ModeratedByName { get; set; }
    [BsonElement("moderatedAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc), BsonIgnoreIfNull] public DateTime? ModeratedAt { get; set; }
}
