using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

public enum AlertSeverity
{
    Mild,
    Moderate,
    Severe
}

public enum AlertKind
{
    Allergy,
    Interaction
}

/// <summary>F18 – two generic medicines that should not be combined without thought. Each pair is stored once, in alphabetical order.</summary>
public class DrugInteraction
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("genericA")]
    public string GenericA { get; set; } = string.Empty;

    [BsonElement("genericB")]
    public string GenericB { get; set; } = string.Empty;

    [BsonElement("severity")]
    [BsonRepresentation(BsonType.String)]
    public AlertSeverity Severity { get; set; }

    [BsonElement("description")]
    public string Description { get; set; } = string.Empty;

    /// <summary>The fixed order in which a pair is stored and looked up, whichever medicine was entered first.</summary>
    public static (string A, string B) Pair(string first, string second)
    {
        var (a, b) = (Medicine.NormalizeName(first), Medicine.NormalizeName(second));
        return string.CompareOrdinal(a, b) <= 0 ? (a, b) : (b, a);
    }
}

/// <summary>F18 – one warning about a prescription, saved inside it with the doctor who acknowledged it.</summary>
public class InteractionAlert
{
    /// <summary>Identifies the same warning between showing it and saving. Different medicines give a different key.</summary>
    [BsonElement("key")]
    public string Key { get; set; } = string.Empty;

    [BsonElement("kind")]
    [BsonRepresentation(BsonType.String)]
    public AlertKind Kind { get; set; }

    [BsonElement("severity")]
    [BsonRepresentation(BsonType.String)]
    public AlertSeverity Severity { get; set; }

    [BsonElement("message")]
    public string Message { get; set; } = string.Empty;

    [BsonElement("acknowledgedByDoctorId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? AcknowledgedByDoctorId { get; set; }

    [BsonElement("acknowledgedByName")]
    public string? AcknowledgedByName { get; set; }

    [BsonElement("acknowledgedAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? AcknowledgedAt { get; set; }
}
