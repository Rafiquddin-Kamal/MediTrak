using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public interface ILabOrderRepository
{
    /// <summary>False if this visit already has an order for the same test (unique index).</summary>
    Task<bool> AddAsync(LabOrder order);
    Task<LabOrder?> GetByIdAsync(string id);
    /// <summary>Newest first.</summary>
    Task<List<LabOrder>> GetForPatientAsync(string patientId);
    Task<List<LabOrder>> GetForVisitAsync(string encounterId);
    /// <summary>Ordered and SampleCollected, oldest first.</summary>
    Task<List<LabOrder>> GetWorklistAsync(int limit);
    /// <summary>ResultUploaded orders of this doctor, oldest first.</summary>
    Task<List<LabOrder>> GetToReviewAsync(string doctorId, int limit);

    // Each step succeeds only from the step before it, so two people cannot do it twice or skip one.
    Task<bool> TryCollectAsync(string id, string userId, string userName, DateTime nowUtc);
    Task<bool> TryAttachResultAsync(string id, ReportFile file);
    Task<bool> TryReviewAsync(string id, string doctorId, string? comment, DateTime nowUtc);
}

/// <summary>File contents, in the database so that every computer running the app can open them.</summary>
public interface IReportFileStore
{
    Task<string> SaveAsync(string name, byte[] content);
    Task<byte[]?> ReadAsync(string fileId);
    Task DeleteAsync(string fileId);
}
