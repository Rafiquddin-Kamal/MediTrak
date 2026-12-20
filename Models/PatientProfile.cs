using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

/// <summary>
/// Patient-specific information. Id is the matching users._id; F8 continues to use that same id.
/// </summary>
public class PatientProfile
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("phone")]
    public string? Phone { get; set; }

    /// <summary>Date of birth stored as a UTC date value (time component should be midnight).</summary>
    [BsonElement("dateOfBirth")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? DateOfBirth { get; set; }

    /// <summary>UTC instant until which new bookings are blocked; null means not blocked.</summary>
    [BsonElement("blockedUntil")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? BlockedUntil { get; set; }

    /// <summary>UTC timestamps of no-shows and late cancellations in the rolling 30-day policy window.</summary>
    [BsonElement("bookingPolicyStrikes")]
    public List<DateTime> BookingPolicyStrikes { get; set; } = [];

    [BsonElement("address")]
    public string? Address { get; set; }

    [BsonElement("createdAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CreatedAt { get; set; }

    [BsonElement("updatedAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? UpdatedAt { get; set; }
}
