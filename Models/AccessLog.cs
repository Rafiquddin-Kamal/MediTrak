using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

/// <summary>What was opened, or that a doctor declared an emergency.</summary>
public enum RecordArea
{
    HealthRecord,
    Visit,
    HistoryEntry,
    Prescription,
    LabReport,
    EmergencyRequest
}

/// <summary>Why access was allowed. None means it was refused.</summary>
public enum AccessBasis
{
    None,
    OwnRecord,
    Consent,
    Appointment,
    Emergency
}

/// <summary>F12 – one attempt to open a patient's record. Entries are only ever added, never changed.</summary>
public class AccessLog
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("patientId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string PatientId { get; set; } = string.Empty;

    [BsonElement("actorId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string ActorId { get; set; } = string.Empty;

    [BsonElement("actorName")]
    public string ActorName { get; set; } = string.Empty;

    [BsonElement("actorRole")]
    [BsonRepresentation(BsonType.String)]
    public Role ActorRole { get; set; }

    [BsonElement("area")]
    [BsonRepresentation(BsonType.String)]
    public RecordArea Area { get; set; }

    [BsonElement("allowed")]
    public bool Allowed { get; set; }

    [BsonElement("basis")]
    [BsonRepresentation(BsonType.String)]
    public AccessBasis Basis { get; set; }

    /// <summary>The doctor's written reason; only on an EmergencyRequest.</summary>
    [BsonElement("reason")]
    [BsonIgnoreIfNull]
    public string? Reason { get; set; }

    [BsonElement("at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime At { get; set; }
}
