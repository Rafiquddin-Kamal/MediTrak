using System.Globalization;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

/// <summary>
/// F2 – one booked visit in one slot. PatientId and DoctorId are users._id values (no second identity).
/// Names are a snapshot taken at booking time, like Encounter.DoctorName in F8.
/// </summary>
public class Appointment
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("slotId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string SlotId { get; set; } = string.Empty;

    [BsonElement("patientId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string PatientId { get; set; } = string.Empty;

    [BsonElement("patientName")]
    public string PatientName { get; set; } = string.Empty;

    [BsonElement("doctorId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string DoctorId { get; set; } = string.Empty;

    [BsonElement("doctorName")]
    public string DoctorName { get; set; } = string.Empty;

    [BsonElement("hospitalId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string HospitalId { get; set; } = string.Empty;

    [BsonElement("hospitalName")]
    public string HospitalName { get; set; } = string.Empty;

    [BsonElement("startUtc")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime StartUtc { get; set; }

    [BsonElement("endUtc")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime EndUtc { get; set; }

    /// <summary>The Asia/Dhaka calendar day of StartUtc, "yyyy-MM-dd". Used by the one-booking-per-day rule.</summary>
    [BsonElement("clinicDate")]
    public string ClinicDate { get; set; } = string.Empty;

    [BsonElement("status")]
    [BsonRepresentation(BsonType.String)]
    public AppointmentStatus Status { get; set; } = AppointmentStatus.Booked;

    /// <summary>
    /// True while the status is one of <see cref="ActiveStatuses"/>. The unique partial indexes use this flag,
    /// so every status change (F3, F11) must set Status and IsActive in the same update.
    /// </summary>
    [BsonElement("isActive")]
    public bool IsActive { get; set; } = true;

    [BsonElement("bookedByUserId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string BookedByUserId { get; set; } = string.Empty;

    [BsonElement("bookedByRole")]
    [BsonRepresentation(BsonType.String)]
    public Role BookedByRole { get; set; }

    /// <summary>Kept for F3 (at most 2 reschedules).</summary>
    [BsonElement("rescheduleCount")]
    public int RescheduleCount { get; set; }

    [BsonElement("createdAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CreatedAt { get; set; }

    [BsonElement("cancelledAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? CancelledAt { get; set; }

    /// <summary>Why the appointment was cancelled, shown to the patient (for example, the doctor removed the day).</summary>
    [BsonElement("cancellationReason")]
    public string? CancellationReason { get; set; }

    /// <summary>F6: explains that a doctor's credential issue requires the patient to contact the clinic.</summary>
    [BsonElement("doctorVerificationIssue")]
    public string? DoctorVerificationIssue { get; set; }

    [BsonElement("doctorVerificationFlaggedAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? DoctorVerificationFlaggedAt { get; set; }

    [BsonElement("updatedAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? UpdatedAt { get; set; }

    /// <summary>Statuses that still hold the slot and count towards the one-booking-per-day rule.</summary>
    public static readonly IReadOnlySet<AppointmentStatus> ActiveStatuses = new HashSet<AppointmentStatus>
    {
        AppointmentStatus.Booked, AppointmentStatus.Confirmed, AppointmentStatus.CheckedIn, AppointmentStatus.InConsultation
    };

    public static bool IsActiveStatus(AppointmentStatus status) => ActiveStatuses.Contains(status);

    /// <summary>Formats a clinic-local date the way <see cref="ClinicDate"/> stores it.</summary>
    public static string ToClinicDate(DateTime clinicLocal) =>
        clinicLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
