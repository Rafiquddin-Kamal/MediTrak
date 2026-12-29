using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

public enum LabSource
{
    /// <summary>Ordered by the treating doctor from a visit.</summary>
    Ordered,
    /// <summary>A report from elsewhere, uploaded by the patient. It starts at ResultUploaded.</summary>
    Outside
}

/// <summary>Always in this order; no step can be skipped or undone.</summary>
public enum LabStatus
{
    Ordered,
    SampleCollected,
    ResultUploaded,
    Reviewed
}

/// <summary>F9 – what is known about an uploaded file. The content is in GridFS under FileId.</summary>
public sealed class ReportFile
{
    [BsonElement("fileId"), BsonRepresentation(BsonType.ObjectId)] public string FileId { get; set; } = string.Empty;
    /// <summary>The uploader's file name, cleaned; only used as the download name.</summary>
    [BsonElement("name")] public string Name { get; set; } = string.Empty;
    /// <summary>Decided from the file's content, never taken from the browser.</summary>
    [BsonElement("contentType")] public string ContentType { get; set; } = string.Empty;
    [BsonElement("size")] public int Size { get; set; }
    [BsonElement("uploadedAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime UploadedAt { get; set; }
    [BsonElement("uploadedByUserId"), BsonRepresentation(BsonType.ObjectId)] public string UploadedByUserId { get; set; } = string.Empty;
    [BsonElement("uploadedByName")] public string UploadedByName { get; set; } = string.Empty;
}

/// <summary>F9 – one lab test, or one outside report, from order to review. Stored in "labOrders".</summary>
public sealed class LabOrder
{
    [BsonId, BsonRepresentation(BsonType.ObjectId)] public string? Id { get; set; }
    [BsonElement("source"), BsonRepresentation(BsonType.String)] public LabSource Source { get; set; }
    [BsonElement("status"), BsonRepresentation(BsonType.String)] public LabStatus Status { get; set; }
    [BsonElement("patientId"), BsonRepresentation(BsonType.ObjectId)] public string PatientId { get; set; } = string.Empty;
    [BsonElement("patientName")] public string PatientName { get; set; } = string.Empty;
    /// <summary>The doctor who reviews it: the one who ordered it, or the one the patient chose.</summary>
    [BsonElement("doctorId"), BsonRepresentation(BsonType.ObjectId)] public string DoctorId { get; set; } = string.Empty;
    [BsonElement("doctorName")] public string DoctorName { get; set; } = string.Empty;
    /// <summary>The visit it was ordered from; not set for an outside report.</summary>
    [BsonElement("encounterId"), BsonRepresentation(BsonType.ObjectId), BsonIgnoreIfNull] public string? EncounterId { get; set; }
    [BsonElement("testName")] public string TestName { get; set; } = string.Empty;
    /// <summary>TestName in lower case with single spaces, for the "once per visit" index.</summary>
    [BsonElement("testKey")] public string TestKey { get; set; } = string.Empty;
    /// <summary>For whoever collects the sample, such as "fasting"; also shown to the patient.</summary>
    [BsonElement("instructions"), BsonIgnoreIfNull] public string? Instructions { get; set; }
    [BsonElement("createdAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc)] public DateTime CreatedAt { get; set; }
    [BsonElement("collectedAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc), BsonIgnoreIfNull] public DateTime? CollectedAt { get; set; }
    [BsonElement("collectedByUserId"), BsonRepresentation(BsonType.ObjectId), BsonIgnoreIfNull] public string? CollectedByUserId { get; set; }
    [BsonElement("collectedByName"), BsonIgnoreIfNull] public string? CollectedByName { get; set; }
    [BsonElement("file"), BsonIgnoreIfNull] public ReportFile? File { get; set; }
    [BsonElement("reviewedAt"), BsonDateTimeOptions(Kind = DateTimeKind.Utc), BsonIgnoreIfNull] public DateTime? ReviewedAt { get; set; }
    [BsonElement("reviewComment"), BsonIgnoreIfNull] public string? ReviewComment { get; set; }

    public static string CleanName(string? name) =>
        string.Join(' ', (name ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
