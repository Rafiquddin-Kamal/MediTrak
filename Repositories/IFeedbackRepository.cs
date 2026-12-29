using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public enum FeedbackWriteResult
{
    Saved,
    /// <summary>The visit already has a review, or the review is already hidden or restored.</summary>
    Conflict,
    /// <summary>The MongoDB server is standalone; transactions need a replica set.</summary>
    TransactionsUnsupported
}

/// <summary>F13. Every write also recalculates the doctor's average and count, in the same transaction.</summary>
public interface IFeedbackRepository
{
    Task<Feedback?> GetByIdAsync(string id);
    Task<Feedback?> GetByAppointmentAsync(string appointmentId);
    Task<List<Feedback>> GetForPatientAsync(string patientId);
    /// <summary>The doctor's reviews that are not hidden, newest first.</summary>
    Task<List<Feedback>> GetVisibleForDoctorAsync(string doctorId, int skip, int limit);
    /// <summary>All doctors' hidden or visible reviews, newest first.</summary>
    Task<List<Feedback>> GetForModerationAsync(bool hidden, int skip, int limit);

    Task<FeedbackWriteResult> AddAsync(Feedback feedback);
    Task<FeedbackWriteResult> HideAsync(Feedback feedback, string reason, string adminId, string adminName, DateTime nowUtc);
    Task<FeedbackWriteResult> RestoreAsync(Feedback feedback, string adminId, string adminName, DateTime nowUtc);
}
