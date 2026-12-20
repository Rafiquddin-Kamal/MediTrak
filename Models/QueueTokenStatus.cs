namespace MediTrack.Web.Models;

/// <summary>F10 queue-token lifecycle. F11 may later coordinate this with appointment status.</summary>
public enum QueueTokenStatus
{
    Waiting,
    Called,
    InConsultation,
    Done,
    Skipped
}
