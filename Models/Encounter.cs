using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

/// <summary>
/// F8 – one clinic visit recorded by a doctor: notes, vitals and diagnosis.
/// Stored in the "encounters" collection.
/// </summary>
public class Encounter
{
    /// <summary>Business rule: the treating doctor may edit a visit record for 24 hours after creating it.</summary>
    public static readonly TimeSpan EditWindow = TimeSpan.FromHours(24);

    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("patientId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string PatientId { get; set; } = string.Empty;

    /// <summary>The treating doctor: the only user who can edit this record.</summary>
    [BsonElement("doctorId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string DoctorId { get; set; } = string.Empty;

    /// <summary>Copied at creation so the record still shows who wrote it if the account changes.</summary>
    [BsonElement("doctorName")]
    public string DoctorName { get; set; } = string.Empty;

    /// <summary>Link to the appointment once booking (F2) and visit status (F11) exist.</summary>
    [BsonElement("appointmentId")]
    [BsonRepresentation(BsonType.ObjectId)]
    [BsonIgnoreIfNull]
    public string? AppointmentId { get; set; }

    [BsonElement("visitDate")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime VisitDate { get; set; }

    [BsonElement("chiefComplaint")]
    public string ChiefComplaint { get; set; } = string.Empty;

    [BsonElement("notes")]
    public string Notes { get; set; } = string.Empty;

    [BsonElement("vitals")]
    public VitalSigns Vitals { get; set; } = new();

    /// <summary>ICD-10 code, stored upper-case (e.g. J06.9).</summary>
    [BsonElement("diagnosisCode")]
    public string DiagnosisCode { get; set; } = string.Empty;

    [BsonElement("diagnosisDescription")]
    public string DiagnosisDescription { get; set; } = string.Empty;

    [BsonElement("createdAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CreatedAt { get; set; }

    [BsonElement("updatedAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    [BsonIgnoreIfNull]
    public DateTime? UpdatedAt { get; set; }

    [BsonIgnore]
    public DateTime EditableUntil => CreatedAt.Add(EditWindow);

    public bool IsLocked(DateTime nowUtc) => nowUtc >= EditableUntil;

    public bool CanBeEditedBy(string doctorId, DateTime nowUtc) =>
        DoctorId == doctorId && !IsLocked(nowUtc);
}
