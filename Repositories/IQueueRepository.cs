using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public enum QueueWriteResult
{
    Success,
    AlreadyCheckedIn,
    NotFound,
    NotWaiting,
    TransactionsUnsupported
}

public sealed record QueueActionResult(QueueWriteResult Outcome, QueueToken? Token = null);

public interface IQueueRepository
{
    Task<int> NextTokenNumberAsync(string doctorId, string clinicDate);
    Task<QueueWriteResult> CheckInAsync(QueueToken token, Appointment appointment, DateTime nowUtc);
    Task<List<QueueToken>> GetQueueAsync(string doctorId, string clinicDate);
    Task<QueueToken?> GetByIdAsync(string tokenId);
    Task<QueueToken?> GetForPatientTodayAsync(string patientId, string clinicDate);
    Task<bool> SetEmergencyAsync(string tokenId, string doctorId, bool isEmergency);
    Task<QueueActionResult> CallNextAsync(string doctorId, string clinicDate, DateTime nowUtc);
    Task<QueueWriteResult> CompleteAsync(string tokenId, string doctorId, DateTime nowUtc);
}
