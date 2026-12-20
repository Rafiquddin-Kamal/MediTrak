using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

/// <summary>One checked-in appointment in the doctor's queue for a Dhaka clinic day.</summary>
public sealed class QueueToken
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("appointmentId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string AppointmentId { get; set; } = string.Empty;

    [BsonElement("doctorId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string DoctorId { get; set; } = string.Empty;

    [BsonElement("doctorName")]
    public string DoctorName { get; set; } = string.Empty;

    [BsonElement("patientId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string PatientId { get; set; } = string.Empty;

    [BsonElement("patientName")]
    public string PatientName { get; set; } = string.Empty;

    [BsonElement("hospitalId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string HospitalId { get; set; } = string.Empty;

    [BsonElement("clinicDate")]
    public string ClinicDate { get; set; } = string.Empty;

    [BsonElement("tokenNumber")]
    public int TokenNumber { get; set; }

    [BsonElement("isEmergency")]
    public bool IsEmergency { get; set; }

    [BsonElement("status")]
    [BsonRepresentation(BsonType.String)]
    public QueueTokenStatus Status { get; set; } = QueueTokenStatus.Waiting;

    [BsonElement("checkedInAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CheckedInAt { get; set; }

    [BsonElement("checkedInByUserId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string CheckedInByUserId { get; set; } = string.Empty;

    [BsonElement("calledAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? CalledAt { get; set; }

    [BsonElement("completedAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? CompletedAt { get; set; }
}

/// <summary>Atomic per-doctor, per-Dhaka-day counter document.</summary>
public sealed class QueueCounter
{
    [BsonId]
    public string Id { get; set; } = string.Empty;

    [BsonElement("seq")]
    public long Sequence { get; set; }
}
