using MediTrack.Web.Models;

namespace MediTrack.Web.Services;

/// <summary>
/// The single authorization and lifecycle rule table for appointment status changes.
/// Persistence remains in the feature repositories so queue/token and slot changes can
/// retain their existing MongoDB transaction boundaries.
/// </summary>
public enum VisitTransitionDecision { Allowed, AccessDenied, InvalidTransition }

public static class VisitStatusPolicy
{
    public static VisitTransitionDecision Evaluate(RecordActor actor, Appointment appointment, AppointmentStatus target)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(appointment);
        return Evaluate(actor, appointment.Status, appointment.IsActive, appointment.PatientId,
            appointment.DoctorId, target);
    }

    public static VisitTransitionDecision Evaluate(RecordActor actor, AppointmentStatus current, bool isActive,
        string? patientId, string? doctorId, AppointmentStatus target)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!isActive)
            return VisitTransitionDecision.InvalidTransition;

        var allowed = (current, target) switch
        {
            (AppointmentStatus.Booked, AppointmentStatus.Confirmed) =>
                actor.Role == Role.Patient && actor.Id == patientId,
            (AppointmentStatus.Confirmed, AppointmentStatus.CheckedIn) => actor.Role == Role.Receptionist,
            (AppointmentStatus.CheckedIn, AppointmentStatus.InConsultation) =>
                actor.Role == Role.Doctor && actor.Id == doctorId,
            (AppointmentStatus.InConsultation, AppointmentStatus.Completed) =>
                actor.Role == Role.Doctor && actor.Id == doctorId,
            (AppointmentStatus.Booked or AppointmentStatus.Confirmed, AppointmentStatus.Cancelled) =>
                actor.Role == Role.Receptionist || actor.Role == Role.Patient && actor.Id == patientId,
            _ => false
        };

        if (allowed) return VisitTransitionDecision.Allowed;

        var transitionExists = (current, target) switch
        {
            (AppointmentStatus.Booked, AppointmentStatus.Confirmed or AppointmentStatus.Cancelled or AppointmentStatus.NoShow) => true,
            (AppointmentStatus.Confirmed, AppointmentStatus.CheckedIn or AppointmentStatus.Cancelled or AppointmentStatus.NoShow) => true,
            (AppointmentStatus.CheckedIn, AppointmentStatus.InConsultation) => true,
            (AppointmentStatus.InConsultation, AppointmentStatus.Completed) => true,
            _ => false
        };
        return transitionExists ? VisitTransitionDecision.AccessDenied : VisitTransitionDecision.InvalidTransition;
    }

}
