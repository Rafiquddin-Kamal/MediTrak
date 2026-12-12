using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

/// <summary>
/// A doctor's recurring weekly working-hours template at one hospital.
/// Times are clinic-local clock times in 24-hour HH:mm format (Asia/Dhaka).
/// The service layer validates the format and ensures breaks fit within the working period.
/// </summary>
public class AvailabilityTemplate
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("doctorId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string DoctorId { get; set; } = string.Empty;

    [BsonElement("hospitalId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string HospitalId { get; set; } = string.Empty;

    [BsonElement("dayOfWeek")]
    [BsonRepresentation(BsonType.String)]
    public DayOfWeek DayOfWeek { get; set; }

    /// <summary>Clinic-local start time, formatted HH:mm (for example, 09:00).</summary>
    [BsonElement("startTime")]
    public string StartTime { get; set; } = "09:00";

    /// <summary>Clinic-local end time, formatted HH:mm (for example, 17:00).</summary>
    [BsonElement("endTime")]
    public string EndTime { get; set; } = "17:00";

    [BsonElement("slotDurationMinutes")]
    public int SlotDurationMinutes { get; set; } = 30;

    [BsonElement("breaks")]
    public List<AvailabilityBreak> Breaks { get; set; } = [];

    [BsonElement("isActive")]
    public bool IsActive { get; set; } = true;

    [BsonElement("createdAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CreatedAt { get; set; }

    [BsonElement("updatedAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? UpdatedAt { get; set; }
}

/// <summary>A recurring break within a weekly availability template.</summary>
public class AvailabilityBreak
{
    /// <summary>Clinic-local start time, formatted HH:mm.</summary>
    [BsonElement("startTime")]
    public string StartTime { get; set; } = string.Empty;

    /// <summary>Clinic-local end time, formatted HH:mm.</summary>
    [BsonElement("endTime")]
    public string EndTime { get; set; } = string.Empty;
}
