using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;

namespace MediTrack.Web.Services;

/// <summary>
/// F2's booking rules 2–5 (approved doctor, booking block, one per doctor per day, no overlap), in one place so that a
/// normal booking (AppointmentService) and an accepted waitlist offer (WaitlistService, F5) follow exactly the same rules.
/// </summary>
public sealed class BookingRules
{
    private readonly IUserRepository _users;
    private readonly IDoctorProfileRepository _doctors;
    private readonly IPatientProfileRepository _patients;
    private readonly IHospitalRepository _hospitals;
    private readonly IAppointmentRepository _appointments;
    private readonly ClinicTime _clinicTime;

    public BookingRules(IUserRepository users, IDoctorProfileRepository doctors, IPatientProfileRepository patients,
        IHospitalRepository hospitals, IAppointmentRepository appointments, ClinicTime clinicTime)
    {
        _users = users;
        _doctors = doctors;
        _patients = patients;
        _hospitals = hospitals;
        _appointments = appointments;
        _clinicTime = clinicTime;
    }

    /// <summary>Rule 2: an active doctor with an Approved profile.</summary>
    public async Task<AppointmentResult<BookableDoctor>> GetBookableDoctorAsync(string doctorId)
    {
        if (!ObjectId.TryParse(doctorId, out _))
            return Fail(AppointmentOutcome.NotFound, "Doctor not found.");

        var user = await _users.GetByIdAsync(doctorId);
        var profile = await _doctors.GetByUserIdAsync(doctorId);
        if (user is null || user.Role != Role.Doctor || profile is null)
            return Fail(AppointmentOutcome.NotFound, "Doctor not found.");
        if (!user.IsActive || profile.VerificationStatus != DoctorVerificationStatus.Approved)
            return Fail(AppointmentOutcome.DoctorNotApproved, $"{user.Name} is not accepting bookings at the moment.");

        return AppointmentResult<BookableDoctor>.Ok(new BookableDoctor(user.Id!, user.Name, profile.Specialty, profile.ConsultationFee));
    }

    /// <summary>Rule 3: the message to show while the patient is blocked (F3), or null. The block ends exactly at BlockedUntil.</summary>
    public async Task<string?> GetBlockMessageAsync(string patientId, DateTime nowUtc)
    {
        var profile = await _patients.GetByUserIdAsync(patientId);
        return profile?.BlockedUntil is { } blockedUntil && blockedUntil > nowUtc
            ? $"Booking is blocked until {_clinicTime.Format(blockedUntil)} because of missed or late-cancelled appointments."
            : null;
    }

    /// <summary>Rules 2–5 for this patient and slot. Returns the doctor. The slot's own status is checked by the caller.</summary>
    public async Task<AppointmentResult<BookableDoctor>> CheckAsync(RecordActor actor, User patient, Slot slot, DateTime nowUtc)
    {
        var doctor = await GetBookableDoctorAsync(slot.DoctorId);
        if (!doctor.Succeeded)
            return doctor;

        if (await GetBlockMessageAsync(patient.Id!, nowUtc) is { } blocked)
            return Fail(AppointmentOutcome.PatientBlocked, blocked);

        // Rules 4 and 5: friendly checks first; the unique index repeats rule 4 inside the transaction.
        var self = actor.Role == Role.Patient;
        if (await _appointments.HasActiveOnDayAsync(patient.Id!, slot.DoctorId, ClinicDateOf(slot)))
            return Fail(AppointmentOutcome.AlreadyBookedThatDay,
                $"{(self ? "You already have" : "This patient already has")} an appointment with {doctor.Value!.Name} on {_clinicTime.FormatDate(slot.StartUtc)}. Only one booking per doctor per day is allowed.");
        if (await _appointments.HasActiveOverlapAsync(patient.Id!, slot.StartUtc, slot.EndUtc))
            return Fail(AppointmentOutcome.OverlappingBooking,
                $"{(self ? "You already have" : "This patient already has")} another appointment at this time.");

        return doctor;
    }

    public string ClinicDateOf(Slot slot) => Appointment.ToClinicDate(_clinicTime.ToLocal(slot.StartUtc));

    public async Task<string> HospitalNameAsync(string hospitalId) =>
        (await _hospitals.GetByIdAsync(hospitalId))?.Name ?? "Hospital";

    /// <summary>The appointment to save, not yet stored.</summary>
    public async Task<Appointment> CreateAppointmentAsync(RecordActor actor, User patient, BookableDoctor doctor, Slot slot, DateTime nowUtc) => new()
    {
        Id = ObjectId.GenerateNewId().ToString(),
        SlotId = slot.Id!,
        PatientId = patient.Id!,
        PatientName = patient.Name,
        DoctorId = slot.DoctorId,
        DoctorName = doctor.Name,
        HospitalId = slot.HospitalId,
        HospitalName = await HospitalNameAsync(slot.HospitalId),
        StartUtc = slot.StartUtc,
        EndUtc = slot.EndUtc,
        ClinicDate = ClinicDateOf(slot),
        Status = ReminderService.StatusFor(slot.StartUtc, nowUtc),   // F14
        IsActive = true,
        BookedByUserId = actor.Id,
        BookedByRole = actor.Role,
        RescheduleCount = 0,
        CreatedAt = nowUtc
    };

    private static AppointmentResult<BookableDoctor> Fail(AppointmentOutcome outcome, string message) =>
        AppointmentResult<BookableDoctor>.Fail(outcome, message);
}
