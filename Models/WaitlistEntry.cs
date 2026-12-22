using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

public enum WaitlistStatus
{
    /// <summary>In line for a freed slot.</summary>
    Waiting,
    /// <summary>A slot is held for this patient until <see cref="WaitlistEntry.OfferExpiresAt"/>.</summary>
    Offered,
    /// <summary>The offer was accepted and an appointment was booked.</summary>
    Accepted,
    Declined,
    /// <summary>The offer was not answered in time.</summary>
    Expired,
    /// <summary>The patient left the waitlist without an offer.</summary>
    Left,
    /// <summary>The day passed, or the doctor removed it.</summary>
    Closed
}

/// <summary>
/// F5 – one patient waiting for any slot of one doctor on one Asia/Dhaka day. First in line = earliest JoinedAt, then Id.
/// The Offer* fields are a snapshot of the offered slot and are only meaningful once a slot has been offered.
/// </summary>
public class WaitlistEntry
{
    /// <summary>How long an offered slot is held for one patient.</summary>
    public static readonly TimeSpan HoldDuration = TimeSpan.FromMinutes(15);

    /// <summary>A slot is only offered if the whole hold ends before the slot starts.</summary>
    public static bool CanBeOffered(DateTime slotStartUtc, DateTime nowUtc) => slotStartUtc > nowUtc + HoldDuration;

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

    /// <summary>The Asia/Dhaka day, "yyyy-MM-dd", in the same format as Appointment.ClinicDate.</summary>
    [BsonElement("clinicDate")]
    public string ClinicDate { get; set; } = string.Empty;

    [BsonElement("status")]
    [BsonRepresentation(BsonType.String)]
    public WaitlistStatus Status { get; set; } = WaitlistStatus.Waiting;

    /// <summary>True while Waiting or Offered. Always written together with Status; a unique partial index uses it.</summary>
    [BsonElement("isActive")]
    public bool IsActive { get; set; } = true;

    [BsonElement("joinedAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime JoinedAt { get; set; }

    [BsonElement("offeredSlotId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? OfferedSlotId { get; set; }

    [BsonElement("offerStartUtc")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? OfferStartUtc { get; set; }

    [BsonElement("offerHospitalName")]
    public string? OfferHospitalName { get; set; }

    /// <summary>The offer can be accepted strictly before this instant.</summary>
    [BsonElement("offerExpiresAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? OfferExpiresAt { get; set; }

    [BsonElement("appointmentId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? AppointmentId { get; set; }

    [BsonElement("updatedAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? UpdatedAt { get; set; }
}
