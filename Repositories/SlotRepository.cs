using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

public sealed class SlotRepository : ISlotRepository
{
    private readonly IMongoCollection<Slot> _slots;

    public SlotRepository(MongoDbContext context) => _slots = context.Slots;

    public Task<List<Slot>> GetOverlappingAsync(string doctorId, DateTime fromUtc, DateTime toUtc) =>
        _slots.Find(s => s.DoctorId == doctorId && s.StartUtc < toUtc && s.EndUtc > fromUtc)
            .SortBy(s => s.StartUtc).ToListAsync();

    /// <summary>Upserts by the unique doctor/start key; existing slots are never overwritten.</summary>
    public async Task<int> InsertIfAbsentAsync(IReadOnlyCollection<Slot> slots)
    {
        if (slots.Count == 0) return 0;

        var writes = slots.Select(slot =>
        {
            var filter = Builders<Slot>.Filter.Eq(s => s.DoctorId, slot.DoctorId) &
                         Builders<Slot>.Filter.Eq(s => s.StartUtc, slot.StartUtc);
            var update = Builders<Slot>.Update
                .SetOnInsert(s => s.DoctorId, slot.DoctorId)
                .SetOnInsert(s => s.HospitalId, slot.HospitalId)
                .SetOnInsert(s => s.AvailabilityTemplateId, slot.AvailabilityTemplateId)
                .SetOnInsert(s => s.StartUtc, slot.StartUtc)
                .SetOnInsert(s => s.EndUtc, slot.EndUtc)
                .SetOnInsert(s => s.Status, SlotStatus.Open)
                .SetOnInsert(s => s.CreatedAt, slot.CreatedAt);
            return new UpdateOneModel<Slot>(filter, update) { IsUpsert = true };
        }).ToList();

        var result = await _slots.BulkWriteAsync(writes, new BulkWriteOptions { IsOrdered = false });
        return (int)result.Upserts.Count;
    }
}
