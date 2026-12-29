using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public interface IReminderRepository
{
    /// <summary>Every reminder (one per start time) of these appointments.</summary>
    Task<List<Reminder>> GetForAppointmentsAsync(IEnumerable<string> appointmentIds);

    /// <summary>Reminders still Pending or Sent.</summary>
    Task<List<Reminder>> GetOpenAsync();

    /// <summary>
    /// Atomically takes the right to send the reminder for this appointment and start time, or returns null.
    /// Null means it was sent already or another worker is sending it. A Pending claim from
    /// <paramref name="staleBeforeUtc"/> or earlier is taken over (that worker stopped), and so is a closed one
    /// (the appointment was moved away and back to the same time).
    /// </summary>
    Task<Reminder?> TryClaimAsync(Appointment appointment, DateTime staleBeforeUtc, DateTime nowUtc);

    Task<bool> MarkSentAsync(string reminderId, string? notificationId, DateTime nowUtc);

    /// <summary>Closes a Pending or Sent reminder; false if it was closed already.</summary>
    Task<bool> CloseAsync(string reminderId, ReminderStatus finalStatus, DateTime nowUtc);
}
