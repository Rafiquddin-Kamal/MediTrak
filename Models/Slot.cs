using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

/// <summary>F2: whether a slot on the booking page can be chosen, from the point of view of the patient being booked for.</summary>
public enum SlotAvailability
{
    Available,
    /// <summary>Booked by another patient: shown greyed out, cannot be chosen.</summary>
    Booked,
    /// <summary>Held for a waitlisted patient (F5): shown greyed out.</summary>
    OnHold,
    /// <summary>Booked by the patient being booked for.</summary>
    YourBooking
}

public enum SlotStatus
{
    Open,
    Held,
    Booked,
    Blocked
}

/// <summary>
/// A concrete appointment slot generated from a doctor's weekly availability.
/// StartUtc and EndUtc are always stored in UTC; the UI converts them using ClinicTime.
/// </summary>
public class Slot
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

    [BsonElement("availabilityTemplateId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string AvailabilityTemplateId { get; set; } = string.Empty;

    [BsonElement("startUtc")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime StartUtc { get; set; }

    [BsonElement("endUtc")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime EndUtc { get; set; }

    [BsonElement("status")]
    [BsonRepresentation(BsonType.String)]
    public SlotStatus Status { get; set; } = SlotStatus.Open;

    /// <summary>Set by F5 when Status is Held.</summary>
    [BsonElement("heldUntil")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? HeldUntil { get; set; }

    /// <summary>Set by F2 when Status is Booked.</summary>
    [BsonElement("appointmentId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? AppointmentId { get; set; }

    [BsonElement("createdAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CreatedAt { get; set; }
}
