using System.Security.Cryptography;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

public enum FillStatus
{
    NotFilled,
    PartlyFilled,
    Filled
}

/// <summary>
/// F17 – one version of the prescription of one visit. An edit never changes a saved version: it adds a new
/// document with the next version number, and the old one stays readable but can no longer be filled.
/// </summary>
public class Prescription
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    /// <summary>The F8 visit it was written for. All versions of one prescription share it.</summary>
    [BsonElement("encounterId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string EncounterId { get; set; } = string.Empty;

    [BsonElement("version")]
    public int Version { get; set; } = 1;

    [BsonElement("isLatest")]
    public bool IsLatest { get; set; } = true;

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

    /// <summary>Random, and different for every version. A pharmacist needs it to fill the prescription (F19).</summary>
    [BsonElement("verificationCode")]
    public string VerificationCode { get; set; } = string.Empty;

    [BsonElement("items")]
    public List<PrescriptionItem> Items { get; set; } = [];

    /// <summary>F18: the safety alerts the doctor acknowledged when saving this version.</summary>
    [BsonElement("alerts")]
    public List<InteractionAlert> Alerts { get; set; } = [];

    /// <summary>
    /// F19: units handed out so far, over all items. Kept here so that "edit" and "fill" can each check it
    /// in the same database operation that makes their change.
    /// </summary>
    [BsonElement("dispensedTotal")]
    public int DispensedTotal { get; set; }

    [BsonElement("createdAt")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CreatedAt { get; set; }

    [BsonIgnore]
    public FillStatus FillStatus =>
        Items.All(i => i.Remaining == 0) ? FillStatus.Filled : DispensedTotal > 0 ? FillStatus.PartlyFilled : FillStatus.NotFilled;

    /// <summary>Business rule: only the latest version can change, and only until a pharmacy has filled part of it.</summary>
    public bool CanBeEditedBy(string doctorId) => IsLatest && DispensedTotal == 0 && DoctorId == doctorId;

    /// <summary>Without 0/O, 1/I/L and U, so a code can be read aloud and typed without mistakes.</summary>
    private const string CodeAlphabet = "23456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const int CodeLength = 10;

    /// <summary>A cryptographically random code such as "7KQ2M-XW9TD".</summary>
    public static string NewVerificationCode() => FormatCode(RandomNumberGenerator.GetString(CodeAlphabet, CodeLength));

    /// <summary>Accepts a typed code in any case, with or without the dash and spaces.</summary>
    public static string NormalizeCode(string? code) =>
        FormatCode(string.Concat((code ?? string.Empty).Where(char.IsAsciiLetterOrDigit)).ToUpperInvariant());

    private static string FormatCode(string code) => code.Length == CodeLength ? $"{code[..5]}-{code[5..]}" : code;
}

/// <summary>One medicine on a prescription. Names are copied, so the prescription still reads the same if the catalog changes.</summary>
public class PrescriptionItem
{
    [BsonElement("medicineId")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string MedicineId { get; set; } = string.Empty;

    [BsonElement("genericName")]
    public string GenericName { get; set; } = string.Empty;

    [BsonElement("brandName")]
    public string BrandName { get; set; } = string.Empty;

    [BsonElement("strength")]
    public string Strength { get; set; } = string.Empty;

    [BsonElement("form")]
    [BsonRepresentation(BsonType.String)]
    public MedicineForm Form { get; set; }

    /// <summary>e.g. "1 tablet".</summary>
    [BsonElement("dosage")]
    public string Dosage { get; set; } = string.Empty;

    /// <summary>e.g. "3 times a day" or "1+0+1".</summary>
    [BsonElement("frequency")]
    public string Frequency { get; set; } = string.Empty;

    [BsonElement("durationDays")]
    public int DurationDays { get; set; }

    /// <summary>Units to hand out in total.</summary>
    [BsonElement("quantity")]
    public int Quantity { get; set; }

    [BsonElement("instructions")]
    [BsonIgnoreIfNull]
    public string? Instructions { get; set; }

    /// <summary>F19: units handed out so far. Never more than Quantity.</summary>
    [BsonElement("dispensed")]
    public int Dispensed { get; set; }

    [BsonIgnore]
    public int Remaining => Math.Max(0, Quantity - Dispensed);

    [BsonIgnore]
    public string DisplayName => $"{BrandName} {Strength}";
}
