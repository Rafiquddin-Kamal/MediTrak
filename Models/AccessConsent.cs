using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

public enum ConsentStatus
{
    Granted,
    Revoked
}

/// <summary>
/// F12 – the patient's latest decision about one doctor; one document per patient and doctor.
/// Without a document the patient has not decided, and an appointment with the doctor gives access.
/// </summary>
public class AccessConsent
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("patientId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string PatientId { get; set; } = string.Empty;

    [BsonElement("doctorId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string DoctorId { get; set; } = string.Empty;

    [BsonElement("doctorName")]
    public string DoctorName { get; set; } = string.Empty;

    [BsonElement("status")]
    [BsonRepresentation(BsonType.String)]
    public ConsentStatus Status { get; set; }

    [BsonElement("decidedAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime DecidedAt { get; set; }
}
