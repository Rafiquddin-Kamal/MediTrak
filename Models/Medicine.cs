using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

public enum MedicineForm
{
    Tablet,
    Capsule,
    Syrup,
    Suspension,
    Injection,
    Cream,
    Ointment,
    Drops,
    Inhaler,
    Other
}

/// <summary>
/// F15 – one product in the shared medicine catalog, e.g. Paracetamol / Napa / 500 mg / Tablet.
/// Holds no quantities: each pharmacy's stock is in <see cref="InventoryBatch"/>.
/// </summary>
public class Medicine
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("genericName")]
    public string GenericName { get; set; } = string.Empty;

    [BsonElement("brandName")]
    public string BrandName { get; set; } = string.Empty;

    /// <summary>As printed on the pack, e.g. "500 mg" or "125 mg/5 ml".</summary>
    [BsonElement("strength")]
    public string Strength { get; set; } = string.Empty;

    [BsonElement("form")]
    [BsonRepresentation(BsonType.String)]
    public MedicineForm Form { get; set; }

    /// <summary>
    /// Optional drug group, e.g. "Penicillin" for amoxicillin. F18 compares it with the patient's allergies,
    /// because an allergy is often recorded for the group and not for each medicine.
    /// </summary>
    [BsonElement("drugGroup")]
    [BsonIgnoreIfNull]
    public string? DrugGroup { get; set; }

    // The normalized copies are used by the unique index (no duplicate medicines) and by F16's
    // "same generic, same strength" substitutes. The originals above are what users see.

    [BsonElement("normalizedGenericName")]
    public string NormalizedGenericName { get; set; } = string.Empty;

    [BsonElement("normalizedBrandName")]
    public string NormalizedBrandName { get; set; } = string.Empty;

    [BsonElement("normalizedStrength")]
    public string NormalizedStrength { get; set; } = string.Empty;

    /// <summary>False hides a discontinued medicine from new stock without breaking old records.</summary>
    [BsonElement("isActive")]
    public bool IsActive { get; set; } = true;

    [BsonElement("createdAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CreatedAt { get; set; }

    [BsonElement("updatedAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    [BsonIgnoreIfNull]
    public DateTime? UpdatedAt { get; set; }

    /// <summary>e.g. "Napa 500 mg".</summary>
    [BsonIgnore]
    public string DisplayName => $"{BrandName} {Strength}";

    /// <summary>Lower-case with single spaces, so "  Napa   Extra " equals "napa extra".</summary>
    public static string NormalizeName(string name) =>
        string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    /// <summary>Lower-case without spaces, so "500 mg" equals "500MG".</summary>
    public static string NormalizeStrength(string strength) =>
        string.Concat(strength.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
}
