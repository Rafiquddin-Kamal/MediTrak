namespace MediTrack.Web.Models;

/// <summary>
/// Every status an appointment can have. F2 creates appointments as Booked; F11 owns the other transitions
/// (Booked → Confirmed → CheckedIn → InConsultation → Completed / Cancelled / NoShow). Stored as text.
/// </summary>
public enum AppointmentStatus
{
    Booked,
    Confirmed,
    CheckedIn,
    InConsultation,
    Completed,
    Cancelled,
    NoShow
}
