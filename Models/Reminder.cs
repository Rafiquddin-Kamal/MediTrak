using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

public enum ReminderStatus
{
    /// <summary>Claimed by a worker, not delivered yet. Retried if the worker stopped in between.</summary>
    Pending,
    Sent,
    /// <summary>The patient confirmed the visit.</summary>
    Confirmed,
    /// <summary>No longer applies: the appointment was cancelled, moved to another time or missed.</summary>
    Cancelled,
    /// <summary>The patient did not confirm in time, so F14 cancelled the appointment.</summary>
    AutoCancelled
}

/// <summary>F14: the request to confirm one appointment at one start time. A rescheduled appointment gets a new one.</summary>
public sealed class Reminder
{
    [BsonId, BsonRepresentation(BsonType.ObjectId)] public string? Id { get; set; }
    [BsonElement("appointmentId"), BsonRepresentation(BsonType.ObjectId)] public string AppointmentId { get; set; } = string.Empty;
    [BsonElement("patientId"), BsonRepresentation(BsonType.ObjectId)] public string PatientId { get; set; } = string.Empty;
    [BsonElement("startUtc"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime StartUtc { get; set; }
    [BsonElement("status"), BsonRepresentation(BsonType.String)] public ReminderStatus Status { get; set; }
    [BsonElement("attemptedAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime AttemptedAt { get; set; }
    [BsonElement("sentAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime? SentAt { get; set; }
    [BsonElement("closedAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime? ClosedAt { get; set; }
    /// <summary>The inbox message, so it can be marked read once it no longer applies.</summary>
    [BsonElement("notificationId"), BsonRepresentation(BsonType.ObjectId)] public string? NotificationId { get; set; }
}
