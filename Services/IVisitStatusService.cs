using MediTrack.Web.Models;

namespace MediTrack.Web.Services;

public enum VisitStatusOutcome { Success, NotFound, AccessDenied, InvalidTransition }
public sealed record VisitStatusResult(VisitStatusOutcome Outcome, string Message) { public bool Succeeded => Outcome == VisitStatusOutcome.Success; }

public interface IVisitStatusService
{
    Task<VisitStatusResult> ConfirmAsync(RecordActor actor, string appointmentId);
    Task<int> ProcessNoShowsAsync(CancellationToken cancellationToken = default);
}
