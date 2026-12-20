using MediTrack.Web.Models;

namespace MediTrack.Web.Services;

public enum QueueOutcome
{
    Success,
    AccessDenied,
    NotFound,
    Invalid,
    TooEarly,
    TooLate,
    AlreadyCheckedIn,
    NotWaiting,
    NoWaitingTokens,
    DatabaseUnavailable
}

public sealed record QueueResult<T>(QueueOutcome Outcome, T? Value = default, string? Message = null)
{
    public bool Succeeded => Outcome == QueueOutcome.Success;
    public static QueueResult<T> Ok(T value) => new(QueueOutcome.Success, value);
    public static QueueResult<T> Fail(QueueOutcome outcome, string message) => new(outcome, default, message);
}

public sealed record QueueDoctor(string Id, string Name);
public sealed record QueueEntry(QueueToken Token, int Position, int EstimatedWaitMinutes, string CheckedInLabel);

public interface IQueueService
{
    Task<QueueResult<IReadOnlyList<QueueDoctor>>> GetDoctorsForCheckInAsync(RecordActor actor);
    Task<QueueResult<IReadOnlyList<Appointment>>> GetAppointmentsForCheckInAsync(RecordActor actor, string doctorId);
    Task<QueueResult<IReadOnlyList<QueueEntry>>> GetReceptionistQueueAsync(RecordActor actor, string doctorId);
    Task<QueueResult<QueueToken>> CheckInAsync(RecordActor actor, string appointmentId, bool isEmergency);
    Task<QueueResult<IReadOnlyList<QueueEntry>>> GetDoctorQueueAsync(RecordActor actor);
    Task<QueueResult<QueueEntry?>> GetPatientStatusAsync(RecordActor actor);
    Task<QueueResult<bool>> SetEmergencyAsync(RecordActor actor, string tokenId, bool isEmergency);
    Task<QueueResult<QueueToken>> CallNextAsync(RecordActor actor);
    Task<QueueResult<bool>> CompleteAsync(RecordActor actor, string tokenId);
}
