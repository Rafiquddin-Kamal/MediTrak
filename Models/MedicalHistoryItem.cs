using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

public enum HistoryItemType
{
    Allergy,
    ChronicCondition,
    Surgery
}

public enum AllergySeverity
{
    Mild,
    Moderate,
    Severe
}

public enum HistoryItemStatus
{
    Active,
    Resolved
}

/// <summary>
/// F8 – a long-term fact about a patient that stays relevant across visits
/// (allergy, chronic condition or past surgery). Stored in the "medicalHistory" collection.
/// Active allergies are read by the drug-interaction check (F18).
/// </summary>
public class MedicalHistoryItem
{
    /// <summary>Business rule: the recording doctor may correct an entry for 24 hours.</summary>
    public static readonly TimeSpan EditWindow = TimeSpan.FromHours(24);

    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("patientId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string PatientId { get; set; } = string.Empty;

    [BsonElement("type")]
    [BsonRepresentation(BsonType.String)]
    public HistoryItemType Type { get; set; }

    /// <summary>e.g. "Penicillin", "Type 2 diabetes", "Appendectomy".</summary>
    [BsonElement("description")]
    public string Description { get; set; } = string.Empty;

    /// <summary>Trimmed, lower-case copy of Description used by the duplicate check and its unique index.</summary>
    [BsonElement("normalizedDescription")]
    public string NormalizedDescription { get; set; } = string.Empty;

    /// <summary>Allergies only.</summary>
    [BsonElement("severity")]
    [BsonRepresentation(BsonType.String)]
    [BsonIgnoreIfNull]
    public AllergySeverity? Severity { get; set; }

    /// <summary>Allergies only, e.g. "Rash", "Anaphylaxis".</summary>
    [BsonElement("reaction")]
    [BsonIgnoreIfNull]
    public string? Reaction { get; set; }

    /// <summary>When the condition started, the allergy was found, or the surgery took place (date only, UTC midnight).</summary>
    [BsonElement("onsetDate")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    [BsonIgnoreIfNull]
    public DateTime? OnsetDate { get; set; }

    [BsonElement("notes")]
    [BsonIgnoreIfNull]
    public string? Notes { get; set; }

    [BsonElement("status")]
    [BsonRepresentation(BsonType.String)]
    public HistoryItemStatus Status { get; set; } = HistoryItemStatus.Active;

    [BsonElement("recordedByDoctorId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string RecordedByDoctorId { get; set; } = string.Empty;

    [BsonElement("recordedByName")]
    public string RecordedByName { get; set; } = string.Empty;

    [BsonElement("createdAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CreatedAt { get; set; }

    [BsonElement("updatedAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    [BsonIgnoreIfNull]
    public DateTime? UpdatedAt { get; set; }

    [BsonElement("resolvedAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    [BsonIgnoreIfNull]
    public DateTime? ResolvedAt { get; set; }

    [BsonElement("resolvedByName")]
    [BsonIgnoreIfNull]
    public string? ResolvedByName { get; set; }

    [BsonIgnore]
    public DateTime EditableUntil => CreatedAt.Add(EditWindow);

    public bool CanBeEditedBy(string doctorId, DateTime nowUtc) =>
        Status == HistoryItemStatus.Active && RecordedByDoctorId == doctorId && nowUtc < EditableUntil;

    public static string Normalize(string description) => description.Trim().ToLowerInvariant();
}
