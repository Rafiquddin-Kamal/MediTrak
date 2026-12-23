using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Services;

namespace MediTrack.Tests.Services;

public class VisitStatusPolicyTests
{
    private const string PatientId = "64b000000000000000000001";
    private const string DoctorId = "64b000000000000000000002";
    private const string OtherId = "64b000000000000000000003";

    private static RecordActor Actor(Role role, string? id = null) =>
        new(id ?? OtherId, "Test actor", role);

    [Theory]
    [InlineData(Role.Patient, AppointmentStatus.Booked, AppointmentStatus.Confirmed)]
    [InlineData(Role.Receptionist, AppointmentStatus.Confirmed, AppointmentStatus.CheckedIn)]
    [InlineData(Role.Doctor, AppointmentStatus.CheckedIn, AppointmentStatus.InConsultation)]
    [InlineData(Role.Doctor, AppointmentStatus.InConsultation, AppointmentStatus.Completed)]
    [InlineData(Role.Patient, AppointmentStatus.Booked, AppointmentStatus.Cancelled)]
    [InlineData(Role.Patient, AppointmentStatus.Confirmed, AppointmentStatus.Cancelled)]
    [InlineData(Role.Receptionist, AppointmentStatus.Booked, AppointmentStatus.Cancelled)]
    [InlineData(Role.Receptionist, AppointmentStatus.Confirmed, AppointmentStatus.Cancelled)]
    public void Approved_user_transitions_are_allowed_for_the_correct_actor(
        Role role, AppointmentStatus current, AppointmentStatus target)
    {
        var actorId = role == Role.Patient ? PatientId : role == Role.Doctor ? DoctorId : OtherId;

        var result = VisitStatusPolicy.Evaluate(Actor(role, actorId), current, true,
            PatientId, DoctorId, target);

        Assert.Equal(VisitTransitionDecision.Allowed, result);
    }

    [Theory]
    [InlineData(Role.Receptionist, AppointmentStatus.Booked, AppointmentStatus.Confirmed)]
    [InlineData(Role.Doctor, AppointmentStatus.Booked, AppointmentStatus.Confirmed)]
    [InlineData(Role.Patient, AppointmentStatus.Confirmed, AppointmentStatus.CheckedIn)]
    [InlineData(Role.Patient, AppointmentStatus.CheckedIn, AppointmentStatus.InConsultation)]
    [InlineData(Role.Receptionist, AppointmentStatus.CheckedIn, AppointmentStatus.InConsultation)]
    [InlineData(Role.Patient, AppointmentStatus.InConsultation, AppointmentStatus.Completed)]
    [InlineData(Role.Receptionist, AppointmentStatus.InConsultation, AppointmentStatus.Completed)]
    [InlineData(Role.Doctor, AppointmentStatus.Booked, AppointmentStatus.Cancelled)]
    [InlineData(Role.Doctor, AppointmentStatus.Booked, AppointmentStatus.NoShow)]
    [InlineData(Role.Admin, AppointmentStatus.Booked, AppointmentStatus.Confirmed)]
    public void Unauthorized_user_transitions_are_denied(
        Role role, AppointmentStatus current, AppointmentStatus target)
    {
        var actorId = role == Role.Patient ? PatientId : role == Role.Doctor ? DoctorId : OtherId;

        var result = VisitStatusPolicy.Evaluate(Actor(role, actorId), current, true,
            PatientId, DoctorId, target);

        Assert.Equal(VisitTransitionDecision.AccessDenied, result);
    }

    [Fact]
    public void Patient_cannot_confirm_or_cancel_another_patients_appointment()
    {
        var appointment = new Appointment
        {
            PatientId = PatientId,
            DoctorId = DoctorId,
            Status = AppointmentStatus.Booked,
            IsActive = true
        };

        Assert.Equal(VisitTransitionDecision.AccessDenied,
            VisitStatusPolicy.Evaluate(Actor(Role.Patient, OtherId), appointment, AppointmentStatus.Confirmed));
        Assert.Equal(VisitTransitionDecision.AccessDenied,
            VisitStatusPolicy.Evaluate(Actor(Role.Patient, OtherId), appointment, AppointmentStatus.Cancelled));
    }

    [Fact]
    public void Doctor_can_only_transition_appointments_assigned_to_that_doctor()
    {
        var result = VisitStatusPolicy.Evaluate(Actor(Role.Doctor, OtherId),
            AppointmentStatus.CheckedIn, true, PatientId, DoctorId, AppointmentStatus.InConsultation);

        Assert.Equal(VisitTransitionDecision.AccessDenied, result);
    }

    [Fact]
    public void Inactive_appointments_cannot_be_transitioned_by_users()
    {
        var result = VisitStatusPolicy.Evaluate(Actor(Role.Patient, PatientId),
            AppointmentStatus.Booked, false, PatientId, DoctorId, AppointmentStatus.Confirmed);

        Assert.Equal(VisitTransitionDecision.InvalidTransition, result);
    }

    [Fact]
    public void Unsupported_status_pairs_are_invalid_transitions_not_permission_failures()
    {
        var result = VisitStatusPolicy.Evaluate(Actor(Role.Doctor, DoctorId),
            AppointmentStatus.Completed, true, PatientId, DoctorId, AppointmentStatus.Confirmed);

        Assert.Equal(VisitTransitionDecision.InvalidTransition, result);
    }
}
