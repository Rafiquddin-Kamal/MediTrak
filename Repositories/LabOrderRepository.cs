using MediTrack.Web.Data;
using MediTrack.Web.Models;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.GridFS;

namespace MediTrack.Web.Repositories;

public sealed class LabOrderRepository : ILabOrderRepository
{
    private readonly IMongoCollection<LabOrder> _orders;
    public LabOrderRepository(MongoDbContext context) => _orders = context.LabOrders;

    public async Task<bool> AddAsync(LabOrder order)
    {
        try { await _orders.InsertOneAsync(order); return true; }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey) { return false; }
    }

    public async Task<LabOrder?> GetByIdAsync(string id) => await _orders.Find(o => o.Id == id).FirstOrDefaultAsync();

    public Task<List<LabOrder>> GetForPatientAsync(string patientId) =>
        _orders.Find(o => o.PatientId == patientId).SortByDescending(o => o.CreatedAt).ToListAsync();

    public Task<List<LabOrder>> GetForVisitAsync(string encounterId) =>
        _orders.Find(o => o.EncounterId == encounterId).SortBy(o => o.CreatedAt).ToListAsync();

    public Task<List<LabOrder>> GetWorklistAsync(int limit) =>
        _orders.Find(o => o.Status == LabStatus.Ordered || o.Status == LabStatus.SampleCollected).SortBy(o => o.CreatedAt).Limit(limit).ToListAsync();

    public Task<List<LabOrder>> GetToReviewAsync(string doctorId, int limit) =>
        _orders.Find(o => o.DoctorId == doctorId && o.Status == LabStatus.ResultUploaded).SortBy(o => o.CreatedAt).Limit(limit).ToListAsync();

    public async Task<bool> TryCollectAsync(string id, string userId, string userName, DateTime nowUtc) =>
        (await _orders.UpdateOneAsync(o => o.Id == id && o.Status == LabStatus.Ordered,
            Builders<LabOrder>.Update.Set(o => o.Status, LabStatus.SampleCollected)
                .Set(o => o.CollectedAt, nowUtc).Set(o => o.CollectedByUserId, userId).Set(o => o.CollectedByName, userName))).ModifiedCount == 1;

    public async Task<bool> TryAttachResultAsync(string id, ReportFile file) =>
        (await _orders.UpdateOneAsync(o => o.Id == id && o.Status == LabStatus.SampleCollected,
            Builders<LabOrder>.Update.Set(o => o.Status, LabStatus.ResultUploaded).Set(o => o.File, file))).ModifiedCount == 1;

    public async Task<bool> TryReviewAsync(string id, string doctorId, string? comment, DateTime nowUtc) =>
        (await _orders.UpdateOneAsync(o => o.Id == id && o.DoctorId == doctorId && o.Status == LabStatus.ResultUploaded,
            Builders<LabOrder>.Update.Set(o => o.Status, LabStatus.Reviewed)
                .Set(o => o.ReviewedAt, nowUtc).Set(o => o.ReviewComment, comment))).ModifiedCount == 1;
}

/// <summary>GridFS bucket "labReports" (collections labReports.files and labReports.chunks). Files get a generated id.</summary>
public sealed class GridFsReportFileStore : IReportFileStore
{
    private readonly GridFSBucket _bucket;
    public GridFsReportFileStore(MongoDbContext context) =>
        _bucket = new GridFSBucket(context.Database, new GridFSBucketOptions { BucketName = "labReports" });

    public async Task<string> SaveAsync(string name, byte[] content) => (await _bucket.UploadFromBytesAsync(name, content)).ToString();

    public async Task<byte[]?> ReadAsync(string fileId)
    {
        try { return await _bucket.DownloadAsBytesAsync(ObjectId.Parse(fileId)); }
        catch (GridFSFileNotFoundException) { return null; }
    }

    public Task DeleteAsync(string fileId) => _bucket.DeleteAsync(ObjectId.Parse(fileId));
}
