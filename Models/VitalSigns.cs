using MongoDB.Bson.Serialization.Attributes;

namespace MediTrack.Web.Models;

/// <summary>Vital signs measured during one visit. Every value is optional.</summary>
public class VitalSigns
{
    [BsonElement("temperatureC")]
    [BsonIgnoreIfNull]
    public double? TemperatureC { get; set; }

    [BsonElement("pulseBpm")]
    [BsonIgnoreIfNull]
    public int? PulseBpm { get; set; }

    [BsonElement("systolicBp")]
    [BsonIgnoreIfNull]
    public int? SystolicBp { get; set; }

    [BsonElement("diastolicBp")]
    [BsonIgnoreIfNull]
    public int? DiastolicBp { get; set; }

    [BsonElement("respiratoryRate")]
    [BsonIgnoreIfNull]
    public int? RespiratoryRate { get; set; }

    [BsonElement("spO2")]
    [BsonIgnoreIfNull]
    public int? SpO2 { get; set; }

    [BsonElement("weightKg")]
    [BsonIgnoreIfNull]
    public double? WeightKg { get; set; }

    [BsonElement("heightCm")]
    [BsonIgnoreIfNull]
    public double? HeightCm { get; set; }

    /// <summary>Body-mass index, calculated (not stored).</summary>
    [BsonIgnore]
    public double? Bmi =>
        WeightKg is > 0 && HeightCm is > 0
            ? Math.Round(WeightKg.Value / Math.Pow(HeightCm.Value / 100.0, 2), 1)
            : null;

    [BsonIgnore]
    public bool IsEmpty =>
        TemperatureC is null && PulseBpm is null && SystolicBp is null && DiastolicBp is null &&
        RespiratoryRate is null && SpO2 is null && WeightKg is null && HeightCm is null;
}
