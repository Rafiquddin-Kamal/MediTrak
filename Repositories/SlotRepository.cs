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

    public async Task<Slot?> GetByIdAsync(string slotId) =>
        await _slots.Find(s => s.Id == slotId).FirstOrDefaultAsync().ConfigureAwait(false);

    public Task<List<Slot>> GetOpenForDoctorAsync(string doctorId, DateTime fromUtc, DateTime toUtc) =>
        _slots.Find(s => s.DoctorId == doctorId && s.Status == SlotStatus.Open && s.StartUtc > fromUtc && s.StartUtc < toUtc)
            .SortBy(s => s.StartUtc).ToListAsync();

    public Task<List<Slot>> GetEarliestOpenPerDoctorAsync(
        IReadOnlyCollection<string> doctorIds, string? hospitalId, DateTime fromUtc, DateTime toUtc)
    {
        if (doctorIds.Count == 0)
            return Task.FromResult(new List<Slot>());

        var f = Builders<Slot>.Filter;
        var filter = f.In(s => s.DoctorId, doctorIds)
                     & f.Eq(s => s.Status, SlotStatus.Open)
                     & f.Gt(s => s.StartUtc, fromUtc)
                     & f.Lt(s => s.StartUtc, toUtc);
        if (!string.IsNullOrWhiteSpace(hospitalId))
            filter &= f.Eq(s => s.HospitalId, hospitalId);

        // $match (uses ix_slots_doctor_status_startUtc) → $sort by start → $group keeps each doctor's first, i.e. earliest, slot.
        return _slots.Aggregate()
            .Match(filter)
            .SortBy(s => s.StartUtc)
            .Group(s => s.DoctorId, g => g.First())
            .ToListAsync();
    }

    public Task<List<Slot>> GetVisibleForDoctorAsync(string doctorId, DateTime fromUtc, DateTime toUtc) =>
        _slots.Find(s => s.DoctorId == doctorId && s.Status != SlotStatus.Blocked && s.StartUtc > fromUtc && s.StartUtc < toUtc)
            .SortBy(s => s.StartUtc).ToListAsync();

    public Task<List<Slot>> GetFromTemplateAsync(string templateId, DateTime afterUtc) =>
        _slots.Find(s => s.AvailabilityTemplateId == templateId && s.StartUtc > afterUtc).SortBy(s => s.StartUtc).ToListAsync();

    public async Task<long> BlockUnbookedAsync(string doctorId, DateTime fromUtc, DateTime toUtc)
    {
        // Conditional: a slot booked at this moment stays Booked and is handled through its appointment.
        var result = await _slots.UpdateManyAsync(
            s => s.DoctorId == doctorId && (s.Status == SlotStatus.Open || s.Status == SlotStatus.Held) &&
                 s.StartUtc > fromUtc && s.StartUtc < toUtc,
            Builders<Slot>.Update.Set(s => s.Status, SlotStatus.Blocked).Set(s => s.HeldUntil, null)).ConfigureAwait(false);
        return result.ModifiedCount;
    }

    public async Task<long> BlockUnbookedOverlappingAsync(string doctorId, DateTime fromUtc, DateTime toUtc, DateTime nowUtc)
    {
        var result = await _slots.UpdateManyAsync(
            s => s.DoctorId == doctorId && (s.Status == SlotStatus.Open || s.Status == SlotStatus.Held) &&
                 s.StartUtc > nowUtc && s.StartUtc < toUtc && s.EndUtc > fromUtc,
            Builders<Slot>.Update.Set(s => s.Status, SlotStatus.Blocked).Set(s => s.HeldUntil, null)).ConfigureAwait(false);
        return result.ModifiedCount;
    }

    public async Task<long> DeleteUnbookedFromTemplateAsync(string templateId, DateTime afterUtc)
    {
        var result = await _slots.DeleteManyAsync(
            s => s.AvailabilityTemplateId == templateId && s.Status != SlotStatus.Booked && s.StartUtc > afterUtc).ConfigureAwait(false);
        return result.DeletedCount;
    }

    public Task<List<Slot>> GetLapsedHoldsAsync(DateTime nowUtc) =>
        _slots.Find(s => s.Status == SlotStatus.Held && s.HeldUntil <= nowUtc).SortBy(s => s.StartUtc).ToListAsync();

    public async Task<bool> EndHoldAsync(string slotId, DateTime expectedHeldUntil, DateTime nowUtc)
    {
        var result = await _slots.UpdateOneAsync(
            s => s.Id == slotId && s.Status == SlotStatus.Held && s.HeldUntil == expectedHeldUntil,
            Builders<Slot>.Update.Set(s => s.HeldUntil, nowUtc)).ConfigureAwait(false);
        return result.MatchedCount == 1;
    }

    public async Task<bool> ReopenHeldAsync(string slotId, DateTime expectedHeldUntil)
    {
        var result = await _slots.UpdateOneAsync(
            s => s.Id == slotId && s.Status == SlotStatus.Held && s.HeldUntil == expectedHeldUntil,
            Builders<Slot>.Update.Set(s => s.Status, SlotStatus.Open).Set(s => s.HeldUntil, null)).ConfigureAwait(false);
        return result.ModifiedCount == 1;
    }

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
