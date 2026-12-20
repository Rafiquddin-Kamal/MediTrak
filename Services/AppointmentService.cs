using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;

namespace MediTrack.Web.Services;

/// <summary>
/// F2 – every booking rule:
/// 1. the slot exists, is Open and starts after now;
/// 2. the doctor is an active user with an Approved profile;
/// 3. the patient is active and not blocked (BlockedUntil is null or not after now);
/// 4. at most one active booking per patient, per doctor, per Dhaka day (also a unique partial index);
/// 5. no two active bookings for the same patient at overlapping times (team default, see README);
/// 6. the slot is reserved and the appointment saved in one transaction, so a slot is never booked twice;
/// 7. Patients book for themselves, Receptionists for a chosen patient, nobody else books.
/// </summary>
public sealed class AppointmentService : IAppointmentService
{
    /// <summary>How far ahead open slots are listed: the same horizon F1 generates.</summary>
    public const int BookingWindowDays = AvailabilityService.GenerationHorizonDays;
    public const int PatientSearchLimit = 25;

    private readonly IUserRepository _users;
    private readonly IDoctorProfileRepository _doctors;
    private readonly IPatientProfileRepository _patients;
    private readonly IHospitalRepository _hospitals;
    private readonly ISlotRepository _slots;
    private readonly IAppointmentRepository _appointments;
    private readonly INotificationService _notifications;
    private readonly ClinicTime _clinicTime;
    private readonly TimeProvider _clock;
    private readonly ILogger<AppointmentService> _logger;

    public AppointmentService(
        IUserRepository users,
        IDoctorProfileRepository doctors,
        IPatientProfileRepository patients,
        IHospitalRepository hospitals,
        ISlotRepository slots,
        IAppointmentRepository appointments,
        INotificationService notifications,
        ClinicTime clinicTime,
        TimeProvider clock,
        ILogger<AppointmentService> logger)
    {
        _users = users;
        _doctors = doctors;
        _patients = patients;
        _hospitals = hospitals;
        _slots = slots;
        _appointments = appointments;
        _notifications = notifications;
        _clinicTime = clinicTime;
        _clock = clock;
        _logger = logger;
    }

    private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

    // ------------------------------------------------------------------ choosing a patient and a doctor

    public async Task<AppointmentResult<IReadOnlyList<User>>> SearchPatientsAsync(RecordActor actor, string? query)
    {
        if (actor.Role != Role.Receptionist)
            return Fail<IReadOnlyList<User>>(AppointmentOutcome.AccessDenied, "Only receptionists can book for other patients.");

        return AppointmentResult<IReadOnlyList<User>>.Ok(await _users.SearchByRoleAsync(Role.Patient, query, PatientSearchLimit));
    }

    public async Task<AppointmentResult<User>> GetPatientForBookingAsync(RecordActor actor, string? patientId)
    {
        string id;
        switch (actor.Role)
        {
            case Role.Patient:
                if (!string.IsNullOrWhiteSpace(patientId) && patientId != actor.Id)
                    return Fail<User>(AppointmentOutcome.AccessDenied, "You can only book and view your own appointments.");
                id = actor.Id;
                break;
            case Role.Receptionist:
                if (string.IsNullOrWhiteSpace(patientId))
                    return Fail<User>(AppointmentOutcome.Invalid, "Choose the patient first.");
                id = patientId;
                break;
            default:
                return Fail<User>(AppointmentOutcome.AccessDenied, "Only patients and receptionists can book appointments.");
        }

        if (!ObjectId.TryParse(id, out _))
            return Fail<User>(AppointmentOutcome.NotFound, "Patient not found.");

        var patient = await _users.GetByIdAsync(id);
        if (patient is null || patient.Role != Role.Patient)
            return Fail<User>(AppointmentOutcome.NotFound, "Patient not found.");
        if (!patient.IsActive)
            return Fail<User>(AppointmentOutcome.Invalid, "This patient account is inactive.");

        return AppointmentResult<User>.Ok(patient);
    }

    public async Task<AppointmentResult<IReadOnlyList<BookableDoctor>>> GetBookableDoctorsAsync(RecordActor actor)
    {
        if (!CanBook(actor))
            return Fail<IReadOnlyList<BookableDoctor>>(AppointmentOutcome.AccessDenied, "Only patients and receptionists can book appointments.");

        var profiles = await _doctors.GetByVerificationStatusAsync(DoctorVerificationStatus.Approved);
        var users = (await _users.GetByIdsAsync(profiles.Select(p => p.Id!)))
            .Where(u => u.IsActive && u.Role == Role.Doctor)
            .ToDictionary(u => u.Id!);

        var doctors = profiles
            .Where(p => p.Id is not null && users.ContainsKey(p.Id))
            .Select(p => new BookableDoctor(p.Id!, users[p.Id!].Name, p.Specialty, p.ConsultationFee))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return AppointmentResult<IReadOnlyList<BookableDoctor>>.Ok(doctors);
    }

    public async Task<AppointmentResult<DoctorSlots>> GetSlotsAsync(RecordActor actor, string doctorId, string? patientId)
    {
        var patient = await GetPatientForBookingAsync(actor, patientId);
        if (!patient.Succeeded)
            return Fail<DoctorSlots>(patient.Outcome, patient.Message!);

        var doctor = await GetBookableDoctorAsync(doctorId);
        if (!doctor.Succeeded)
            return Fail<DoctorSlots>(doctor.Outcome, doctor.Message!);

        var now = UtcNow;
        var slots = await _slots.GetVisibleForDoctorAsync(doctorId, now, now.AddDays(BookingWindowDays));
        var mine = (await _appointments.GetForPatientAsync(patient.Value!.Id!))
            .Where(a => a.IsActive).Select(a => a.SlotId).ToHashSet();
        var hospitalNames = await HospitalNamesAsync();
        var options = slots
            .Select(s => new SlotOption(s.Id!, hospitalNames.GetValueOrDefault(s.HospitalId, "Hospital"), s.StartUtc, s.EndUtc,
                s.Status switch
                {
                    SlotStatus.Open => SlotAvailability.Available,
                    SlotStatus.Held => SlotAvailability.OnHold,
                    _ => mine.Contains(s.Id!) ? SlotAvailability.YourBooking : SlotAvailability.Booked
                }))
            .ToList();
        return AppointmentResult<DoctorSlots>.Ok(new DoctorSlots(doctor.Value!, options));
    }

    // ------------------------------------------------------------------ booking

    public async Task<AppointmentResult<Appointment>> BookAsync(RecordActor actor, string slotId, string? patientId)
    {
        // Rule 7: who is booking, and for whom.
        var patientResult = await GetPatientForBookingAsync(actor, patientId);
        if (!patientResult.Succeeded)
            return Fail<Appointment>(patientResult.Outcome, patientResult.Message!);
        var patient = patientResult.Value!;

        // Rule 1: the slot.
        // A missing slot is reported like a taken one: it may have been removed since the page was loaded.
        var slot = ObjectId.TryParse(slotId, out _) ? await _slots.GetByIdAsync(slotId) : null;
        if (slot is null)
            return Fail<Appointment>(AppointmentOutcome.SlotUnavailable, "That appointment slot is no longer available. Please choose another time.");

        var now = UtcNow;
        if (slot.StartUtc <= now)
            return Fail<Appointment>(AppointmentOutcome.SlotInPast, "This slot has already started. Please choose a later time.");
        if (slot.Status != SlotStatus.Open)
            return Fail<Appointment>(AppointmentOutcome.SlotUnavailable, "This slot is no longer available. Please choose another time.");

        // Rule 2: the doctor.
        var doctor = await GetBookableDoctorAsync(slot.DoctorId);
        if (!doctor.Succeeded)
            return Fail<Appointment>(doctor.Outcome, doctor.Message!);

        // Rule 3: the booking block (set by F3).
        var profile = await _patients.GetByUserIdAsync(patient.Id!);
        if (profile?.BlockedUntil is { } blockedUntil && blockedUntil > now)
            return Fail<Appointment>(AppointmentOutcome.PatientBlocked,
                $"Booking is blocked until {_clinicTime.Format(blockedUntil)} because of missed or late-cancelled appointments.");

        // Rules 4 and 5: friendly checks first; the unique index repeats rule 4 inside the transaction.
        var clinicDate = Appointment.ToClinicDate(_clinicTime.ToLocal(slot.StartUtc));
        if (await _appointments.HasActiveOnDayAsync(patient.Id!, slot.DoctorId, clinicDate))
            return Fail<Appointment>(AppointmentOutcome.AlreadyBookedThatDay,
                $"{Who(actor)} already {(actor.Role == Role.Patient ? "have" : "has")} an appointment with {doctor.Value!.Name} on {_clinicTime.FormatDate(slot.StartUtc)}. Only one booking per doctor per day is allowed.");
        if (await _appointments.HasActiveOverlapAsync(patient.Id!, slot.StartUtc, slot.EndUtc))
            return Fail<Appointment>(AppointmentOutcome.OverlappingBooking,
                $"{Who(actor)} already {(actor.Role == Role.Patient ? "have" : "has")} another appointment at this time.");

        var hospital = await _hospitals.GetByIdAsync(slot.HospitalId);
        var appointment = new Appointment
        {
            Id = ObjectId.GenerateNewId().ToString(),
            SlotId = slot.Id!,
            PatientId = patient.Id!,
            PatientName = patient.Name,
            DoctorId = slot.DoctorId,
            DoctorName = doctor.Value!.Name,
            HospitalId = slot.HospitalId,
            HospitalName = hospital?.Name ?? "Hospital",
            StartUtc = slot.StartUtc,
            EndUtc = slot.EndUtc,
            ClinicDate = clinicDate,
            Status = AppointmentStatus.Booked,
            IsActive = true,
            BookedByUserId = actor.Id,
            BookedByRole = actor.Role,
            RescheduleCount = 0,
            CreatedAt = now
        };

        // Rule 6: reserve the slot and save the appointment together.
        var written = await _appointments.BookAsync(appointment, now);
        switch (written)
        {
            case BookingWriteResult.Booked:
                await NotifyAsync(appointment);
                return AppointmentResult<Appointment>.Ok(appointment);
            case BookingWriteResult.DuplicateDay:
                return Fail<Appointment>(AppointmentOutcome.AlreadyBookedThatDay,
                    "An appointment with this doctor on this day was booked a moment ago. Only one booking per doctor per day is allowed.");
            case BookingWriteResult.TransactionsUnsupported:
                return Fail<Appointment>(AppointmentOutcome.DatabaseUnavailable,
                    "Booking needs MongoDB transactions, which require a replica set. Use the Atlas cluster, or run local MongoDB as a replica set (see README section 2).");
            default:
                return Fail<Appointment>(AppointmentOutcome.SlotUnavailable, "This slot has just been taken. Please choose another time.");
        }
    }

    // ------------------------------------------------------------------ F3 – cancellation, rescheduling and booking policy

    public const int MaximumReschedules = 2;
    public static readonly TimeSpan ChangeCutoff = TimeSpan.FromHours(2);
    public static readonly TimeSpan LateCancellationWindow = TimeSpan.FromHours(24);

    public async Task<AppointmentResult<Appointment>> GetAppointmentForChangeAsync(RecordActor actor, string appointmentId)
    {
        if (actor.Role is not (Role.Patient or Role.Receptionist))
            return Fail<Appointment>(AppointmentOutcome.AccessDenied, "Only patients and receptionists can change appointments.");
        if (!ObjectId.TryParse(appointmentId, out _))
            return Fail<Appointment>(AppointmentOutcome.NotFound, "Appointment not found.");
        var appointment = await _appointments.GetByIdAsync(appointmentId);
        if (appointment is null) return Fail<Appointment>(AppointmentOutcome.NotFound, "Appointment not found.");
        if (actor.Role == Role.Patient && appointment.PatientId != actor.Id)
            return Fail<Appointment>(AppointmentOutcome.AccessDenied, "You can only change your own appointments.");
        return AppointmentResult<Appointment>.Ok(appointment);
    }

    public async Task<AppointmentResult<Appointment>> CancelAsync(RecordActor actor, string appointmentId)
    {
        var found = await GetAppointmentForChangeAsync(actor, appointmentId);
        if (!found.Succeeded) return found;
        var appointment = found.Value!;
        var now = UtcNow;
        if (!appointment.IsActive || appointment.Status is not (AppointmentStatus.Booked or AppointmentStatus.Confirmed))
            return Fail<Appointment>(AppointmentOutcome.Invalid, "Only booked or confirmed appointments can be cancelled.");
        if (appointment.StartUtc - now <= ChangeCutoff)
            return Fail<Appointment>(AppointmentOutcome.TooLateToChange, "Appointments cannot be cancelled or rescheduled within 2 hours of their start time.");

        var late = appointment.StartUtc - now < LateCancellationWindow;
        var reason = actor.Role == Role.Patient ? "Cancelled by the patient." : $"Cancelled by receptionist {actor.Name}.";
        var written = await _appointments.CancelAndReleaseSlotAsync(appointment, reason, SlotRelease.Open, now, enforcePatientChangeCutoff: true, recordLateCancellationStrike: late);
        if (written == CancelWriteResult.TransactionsUnsupported)
            return Fail<Appointment>(AppointmentOutcome.DatabaseUnavailable, "Cancellation requires MongoDB transactions. Use a replica set.");
        if (written != CancelWriteResult.Cancelled)
            return Fail<Appointment>(AppointmentOutcome.Invalid, "This appointment has already changed. Refresh and try again.");

        appointment.Status = AppointmentStatus.Cancelled;
        appointment.IsActive = false;
        appointment.CancelledAt = now;
        appointment.CancellationReason = reason;
        appointment.UpdatedAt = now;
        if (late) await NotifyIfBlockedAsync(appointment.PatientId, now);
        await NotifyCancellationAsync(appointment, reason);
        return AppointmentResult<Appointment>.Ok(appointment);
    }

    public async Task<AppointmentResult<Appointment>> RescheduleAsync(RecordActor actor, string appointmentId, string replacementSlotId)
    {
        var found = await GetAppointmentForChangeAsync(actor, appointmentId);
        if (!found.Succeeded) return found;
        var appointment = found.Value!;
        var now = UtcNow;
        if (!appointment.IsActive || appointment.Status is not (AppointmentStatus.Booked or AppointmentStatus.Confirmed))
            return Fail<Appointment>(AppointmentOutcome.Invalid, "Only booked or confirmed appointments can be rescheduled.");
        if (appointment.StartUtc - now <= ChangeCutoff)
            return Fail<Appointment>(AppointmentOutcome.TooLateToChange, "Appointments cannot be cancelled or rescheduled within 2 hours of their start time.");
        if (appointment.RescheduleCount >= MaximumReschedules)
            return Fail<Appointment>(AppointmentOutcome.RescheduleLimitReached, "This appointment has already been rescheduled twice.");
        if (!ObjectId.TryParse(replacementSlotId, out _))
            return Fail<Appointment>(AppointmentOutcome.SlotUnavailable, "Choose a valid replacement time.");
        var replacement = await _slots.GetByIdAsync(replacementSlotId);
        if (replacement is null || replacement.Status != SlotStatus.Open || replacement.StartUtc <= now ||
            replacement.StartUtc > now.AddDays(BookingWindowDays) || replacement.Id == appointment.SlotId)
            return Fail<Appointment>(AppointmentOutcome.SlotUnavailable, "That replacement slot is no longer available or is outside the booking window.");

        var profile = await _patients.GetByUserIdAsync(appointment.PatientId);
        if (profile?.BlockedUntil is { } blockedUntil && blockedUntil > now)
            return Fail<Appointment>(AppointmentOutcome.PatientBlocked, $"Booking is blocked until {_clinicTime.Format(blockedUntil)} because of missed or late-cancelled appointments.");
        var doctor = await GetBookableDoctorAsync(replacement.DoctorId);
        if (!doctor.Succeeded) return Fail<Appointment>(doctor.Outcome, doctor.Message!);
        var hospital = await _hospitals.GetByIdAsync(replacement.HospitalId);
        var clinicDate = Appointment.ToClinicDate(_clinicTime.ToLocal(replacement.StartUtc));
        var otherAppointments = await _appointments.GetForPatientAsync(appointment.PatientId);
        if (otherAppointments.Any(a => a.Id != appointment.Id && a.IsActive && a.DoctorId == replacement.DoctorId && a.ClinicDate == clinicDate))
            return Fail<Appointment>(AppointmentOutcome.AlreadyBookedThatDay, "The patient already has an active appointment with this doctor on that clinic day.");
        if (otherAppointments.Any(a => a.Id != appointment.Id && a.IsActive && a.StartUtc < replacement.EndUtc && a.EndUtc > replacement.StartUtc))
            return Fail<Appointment>(AppointmentOutcome.OverlappingBooking, "The patient already has another appointment at that time.");

        // Pass the replacement snapshot through the existing appointment object; the repository commits
        // the appointment update and both slot changes in one transaction.
        var previous = new Appointment
        {
            Id = appointment.Id, SlotId = appointment.SlotId, PatientId = appointment.PatientId,
            PatientName = appointment.PatientName, DoctorId = appointment.DoctorId, DoctorName = appointment.DoctorName,
            HospitalId = appointment.HospitalId, HospitalName = appointment.HospitalName, StartUtc = appointment.StartUtc,
            EndUtc = appointment.EndUtc, ClinicDate = appointment.ClinicDate, Status = appointment.Status,
            IsActive = appointment.IsActive, RescheduleCount = appointment.RescheduleCount
        };
        appointment.DoctorId = replacement.DoctorId;
        appointment.DoctorName = doctor.Value!.Name;
        appointment.HospitalId = replacement.HospitalId;
        appointment.HospitalName = hospital?.Name ?? "Hospital";
        appointment.ClinicDate = clinicDate;
        var written = await _appointments.RescheduleAsync(appointment, replacement, now);
        if (written != RescheduleWriteResult.Rescheduled)
        {
            appointment.DoctorId = previous.DoctorId; appointment.DoctorName = previous.DoctorName;
            appointment.HospitalId = previous.HospitalId; appointment.HospitalName = previous.HospitalName;
            appointment.ClinicDate = previous.ClinicDate;
            return written switch
            {
                RescheduleWriteResult.TransactionsUnsupported => Fail<Appointment>(AppointmentOutcome.DatabaseUnavailable, "Rescheduling requires MongoDB transactions. Use a replica set."),
                RescheduleWriteResult.RescheduleLimitReached => Fail<Appointment>(AppointmentOutcome.RescheduleLimitReached, "This appointment has already been rescheduled twice."),
                RescheduleWriteResult.DuplicateDay => Fail<Appointment>(AppointmentOutcome.AlreadyBookedThatDay, "The patient already has an appointment with this doctor on that clinic day."),
                _ => Fail<Appointment>(AppointmentOutcome.SlotUnavailable, "The replacement slot or original appointment changed. Refresh and try again.")
            };
        }
        appointment.SlotId = replacement.Id!;
        appointment.StartUtc = replacement.StartUtc; appointment.EndUtc = replacement.EndUtc;
        appointment.RescheduleCount++;
        appointment.UpdatedAt = now;
        await NotifyRescheduledAsync(appointment);
        return AppointmentResult<Appointment>.Ok(appointment);
    }

    private async Task NotifyIfBlockedAsync(string patientId, DateTime now)
    {
        try
        {
            var profile = await _patients.GetByUserIdAsync(patientId);
            if (profile?.BlockedUntil is not { } until || until <= now) return;
            await _notifications.SendAsync(patientId, NotificationCategory.Appointment, "Temporary booking restriction",
                $"Three no-shows or late cancellations within 30 days have triggered a 7-day booking restriction, ending {_clinicTime.Format(until)}.", "/Appointment/Mine");
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Could not notify patient {PatientId} about booking restriction.", patientId); }
    }

    private async Task NotifyCancellationAsync(Appointment appointment, string reason)
    {
        await TryNotifyAppointmentPartyAsync(appointment.PatientId, AppointmentNotices.CancelledTitle,
            $"Your appointment with {appointment.DoctorName} on {_clinicTime.Format(appointment.StartUtc)} has been cancelled. {reason} The released slot is available for booking.",
            "/Appointment/Book", appointment.Id);
        await TryNotifyAppointmentPartyAsync(appointment.DoctorId, "Appointment cancelled",
            $"{appointment.PatientName}'s appointment on {_clinicTime.Format(appointment.StartUtc)} was cancelled.",
            "/Appointment/Schedule", appointment.Id);
    }

    private async Task NotifyRescheduledAsync(Appointment appointment)
    {
        await TryNotifyAppointmentPartyAsync(appointment.PatientId, "Appointment rescheduled",
            $"Your appointment with {appointment.DoctorName} is now scheduled for {_clinicTime.Format(appointment.StartUtc)} at {appointment.HospitalName}.",
            "/Appointment/Mine", appointment.Id);
        await TryNotifyAppointmentPartyAsync(appointment.DoctorId, "Appointment rescheduled",
            $"{appointment.PatientName}'s appointment is now scheduled for {_clinicTime.Format(appointment.StartUtc)}.",
            "/Appointment/Schedule", appointment.Id);
    }

    private async Task TryNotifyAppointmentPartyAsync(string recipientId, string title, string message, string actionUrl, string? appointmentId)
    {
        try { await _notifications.SendAsync(recipientId, NotificationCategory.Appointment, title, message, actionUrl); }
        catch (Exception ex) { _logger.LogWarning(ex, "Appointment notification {Title} failed for {AppointmentId}.", title, appointmentId); }
    }

    // ------------------------------------------------------------------ lists

    public async Task<AppointmentResult<IReadOnlyList<Appointment>>> GetPatientAppointmentsAsync(RecordActor actor, string? patientId)
    {
        var patient = await GetPatientForBookingAsync(actor, patientId);
        if (!patient.Succeeded)
            return Fail<IReadOnlyList<Appointment>>(patient.Outcome, patient.Message!);

        return AppointmentResult<IReadOnlyList<Appointment>>.Ok(await _appointments.GetForPatientAsync(patient.Value!.Id!));
    }

    public async Task<AppointmentResult<IReadOnlyList<Appointment>>> GetDoctorScheduleAsync(RecordActor actor)
    {
        if (actor.Role != Role.Doctor)
            return Fail<IReadOnlyList<Appointment>>(AppointmentOutcome.AccessDenied, "Only doctors have an appointment schedule.");

        var startOfToday = _clinicTime.ToUtc(_clinicTime.ToLocal(UtcNow).Date);
        var appointments = await _appointments.GetForDoctorAsync(actor.Id, startOfToday, startOfToday.AddDays(BookingWindowDays + 1));
        return AppointmentResult<IReadOnlyList<Appointment>>.Ok(appointments);
    }

    // ------------------------------------------------------------------ helpers

    private static bool CanBook(RecordActor actor) => actor.Role is Role.Patient or Role.Receptionist;

    private static string Who(RecordActor actor) => actor.Role == Role.Patient ? "You" : "This patient";

    private static AppointmentResult<T> Fail<T>(AppointmentOutcome outcome, string message) =>
        AppointmentResult<T>.Fail(outcome, message);

    private async Task<AppointmentResult<BookableDoctor>> GetBookableDoctorAsync(string doctorId)
    {
        if (!ObjectId.TryParse(doctorId, out _))
            return Fail<BookableDoctor>(AppointmentOutcome.NotFound, "Doctor not found.");

        var user = await _users.GetByIdAsync(doctorId);
        var profile = await _doctors.GetByUserIdAsync(doctorId);
        if (user is null || user.Role != Role.Doctor || profile is null)
            return Fail<BookableDoctor>(AppointmentOutcome.NotFound, "Doctor not found.");
        if (!user.IsActive || profile.VerificationStatus != DoctorVerificationStatus.Approved)
            return Fail<BookableDoctor>(AppointmentOutcome.DoctorNotApproved, $"{user.Name} is not accepting bookings at the moment.");

        return AppointmentResult<BookableDoctor>.Ok(new BookableDoctor(user.Id!, user.Name, profile.Specialty, profile.ConsultationFee));
    }

    private async Task<Dictionary<string, string>> HospitalNamesAsync() =>
        (await _hospitals.GetActiveAsync()).Where(h => h.Id is not null).ToDictionary(h => h.Id!, h => h.Name);

    /// <summary>The booking is already saved: a failed notification is logged, never reported as a failed booking.</summary>
    private async Task NotifyAsync(Appointment appointment)
    {
        var when = _clinicTime.Format(appointment.StartUtc);
        try
        {
            await _notifications.SendAsync(appointment.PatientId, NotificationCategory.Appointment, "Appointment booked",
                $"Your appointment with {appointment.DoctorName} at {appointment.HospitalName} is booked for {when}.",
                "/Appointment/Mine");
            await _notifications.SendAsync(appointment.DoctorId, NotificationCategory.Appointment, "New appointment",
                $"{appointment.PatientName} booked an appointment at {appointment.HospitalName} for {when}.",
                "/Appointment/Schedule");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Appointment {AppointmentId} was booked, but a notification could not be sent.", appointment.Id);
        }
    }
}
