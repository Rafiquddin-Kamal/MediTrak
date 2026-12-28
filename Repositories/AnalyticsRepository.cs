using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Bson;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

/// <summary>F20 – MongoDB does the counting, so the app never loads the appointments themselves.</summary>
public class AnalyticsRepository : IAnalyticsRepository
{
    private readonly IMongoCollection<Appointment> _appointments;
    private readonly IMongoCollection<Prescription> _prescriptions;
    private readonly string _profiles;
    private readonly string _departments;
    private readonly string _hospitals;

    public AnalyticsRepository(MongoDbContext context)
    {
        _appointments = context.Appointments;
        _prescriptions = context.Prescriptions;
        _profiles = context.DoctorProfiles.CollectionNamespace.CollectionName;
        _departments = context.Departments.CollectionNamespace.CollectionName;
        _hospitals = context.Hospitals.CollectionNamespace.CollectionName;
    }

    public async Task<Dictionary<AppointmentStatus, int>> CountByStatusAsync(DateTime fromUtc, DateTime toUtc)
    {
        var counts = await _appointments.Aggregate()
            .Match(a => a.StartUtc >= fromUtc && a.StartUtc < toUtc)
            .Group(a => a.Status, g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync();
        return counts.ToDictionary(c => c.Status, c => c.Count);
    }

    public async Task<List<DepartmentCount>> CountByDepartmentAsync(DateTime fromUtc, DateTime toUtc)
    {
        // Counted per doctor first, so the joins run once per doctor and not once per appointment.
        var rows = await NotCancelled(fromUtc, toUtc)
            .AppendStage<BsonDocument>("{ $group: { _id: '$doctorId', count: { $sum: 1 } } }")
            .AppendStage<BsonDocument>(Lookup(_profiles, "_id", "profile"))
            .AppendStage<BsonDocument>(Lookup(_departments, "profile.departmentId", "department"))
            .AppendStage<BsonDocument>("{ $group: { _id: { $first: '$department' }, count: { $sum: '$count' } } }")
            .AppendStage<BsonDocument>(Lookup(_hospitals, "_id.hospitalId", "hospital"))
            .AppendStage<BsonDocument>("{ $project: { _id: 0, department: '$_id.name', hospital: { $first: '$hospital.name' }, count: 1 } }")
            .AppendStage<BsonDocument>("{ $sort: { count: -1, department: 1, hospital: 1 } }")
            .ToListAsync();
        return rows.Select(r => new DepartmentCount(Text(r, "hospital"), Text(r, "department"), r["count"].ToInt32())).ToList();
    }

    public async Task<List<HourCount>> CountByHourAsync(DateTime fromUtc, DateTime toUtc, TimeSpan utcOffset)
    {
        var offset = $"{(utcOffset < TimeSpan.Zero ? "-" : "+")}{utcOffset:hh\\:mm}";
        var rows = await NotCancelled(fromUtc, toUtc)
            .AppendStage<BsonDocument>(new BsonDocument("$group", new BsonDocument
            {
                { "_id", new BsonDocument("$hour", new BsonDocument { { "date", "$startUtc" }, { "timezone", offset } }) },
                { "count", new BsonDocument("$sum", 1) }
            }))
            .AppendStage<BsonDocument>("{ $sort: { _id: 1 } }")
            .ToListAsync();
        return rows.Select(r => new HourCount(r["_id"].ToInt32(), r["count"].ToInt32())).ToList();
    }

    public async Task<List<MedicineCount>> TopMedicinesAsync(DateTime fromUtc, DateTime toUtc, int limit)
    {
        // A medicine is listed once per prescription (F17), so counting items counts prescriptions.
        var rows = await _prescriptions.Aggregate()
            .Match(p => p.IsLatest && p.CreatedAt >= fromUtc && p.CreatedAt < toUtc)
            .AppendStage<BsonDocument>("{ $unwind: '$items' }")
            .AppendStage<BsonDocument>("""
                { $group: { _id: '$items.medicineId', brand: { $last: '$items.brandName' }, strength: { $last: '$items.strength' },
                            generic: { $last: '$items.genericName' }, prescriptions: { $sum: 1 }, units: { $sum: '$items.quantity' } } }
                """)
            .AppendStage<BsonDocument>("{ $sort: { prescriptions: -1, units: -1, brand: 1, _id: 1 } }")
            .Limit(limit)
            .ToListAsync();
        return rows.Select(r => new MedicineCount($"{r["brand"].AsString} {r["strength"].AsString}", r["generic"].AsString,
            r["prescriptions"].ToInt32(), r["units"].ToInt32())).ToList();
    }

    private IAggregateFluent<Appointment> NotCancelled(DateTime fromUtc, DateTime toUtc) =>
        _appointments.Aggregate().Match(a => a.StartUtc >= fromUtc && a.StartUtc < toUtc && a.Status != AppointmentStatus.Cancelled);

    private static BsonDocument Lookup(string collection, string localField, string name) => new("$lookup", new BsonDocument
    {
        { "from", collection }, { "localField", localField }, { "foreignField", "_id" }, { "as", name }
    });

    private static string? Text(BsonDocument row, string field) => row.GetValue(field, BsonNull.Value) is BsonString text ? text.Value : null;
}
