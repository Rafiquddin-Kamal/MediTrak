using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

public enum DoctorVerificationStatus
{
    Pending,
    Approved,
    Rejected,
    Suspended
}

/// <summary>
/// Doctor-specific information. Id is the matching users._id; there is no second doctor identity.
/// </summary>
public class DoctorProfile
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("specialty")]
    public string Specialty { get; set; } = string.Empty;

    [BsonElement("departmentId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? DepartmentId { get; set; }

    [BsonElement("consultationFee")]
    [BsonRepresentation(BsonType.Decimal128)]
    public decimal ConsultationFee { get; set; }

    [BsonElement("licenceNumber")]
    public string LicenceNumber { get; set; } = string.Empty;

    [BsonElement("verificationStatus")]
    [BsonRepresentation(BsonType.String)]
    public DoctorVerificationStatus VerificationStatus { get; set; } = DoctorVerificationStatus.Pending;

    /// <summary>Expiry date supplied during registration/review. Stored as a UTC date boundary.</summary>
    [BsonElement("licenceExpiryDate")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? LicenceExpiryDate { get; set; }

    [BsonElement("verificationReason")]
    public string? VerificationReason { get; set; }

    [BsonElement("verifiedByUserId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? VerifiedByUserId { get; set; }

    [BsonElement("verifiedAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? VerifiedAt { get; set; }

    [BsonElement("ratingAverage")]
    public double RatingAverage { get; set; }

    [BsonElement("ratingCount")]
    public int RatingCount { get; set; }

    [BsonElement("createdAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CreatedAt { get; set; }

    [BsonElement("updatedAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? UpdatedAt { get; set; }
}
