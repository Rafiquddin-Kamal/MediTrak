using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;

namespace MediTrack.Web.Services;

/// <summary>
/// F10 business rules. All clinic-day calculations use Asia/Dhaka; all persisted instants remain UTC.
/// </summary>
public sealed class QueueService : IQueueService
{
    public const int CheckInEarlyMinutes = 60;
    private const int DoctorSearchLimit = 100;

    private readonly IUserRepository _users;
    private readonly IAppointmentRepository _appointments;
    private readonly IQueueRepository _queue;
    private readonly INotificationService _notifications;
    private readonly ClinicTime _clinicTime;
    private readonly TimeProvider _clock;
    private readonly ILogger<QueueService> _logger;

    public QueueService(IUserRepository users, IAppointmentRepository appointments, IQueueRepository queue,
        INotificationService notifications, ClinicTime clinicTime, TimeProvider clock, ILogger<QueueService> logger)
    {
        _users = users;
        _appointments = appointments;
        _queue = queue;
        _notifications = notifications;
        _clinicTime = clinicTime;
        _clock = clock;
        _logger = logger;
    }

    private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;
    private string Today => Appointment.ToClinicDate(_clinicTime.ToLocal(UtcNow));

    public async Task<QueueResult<IReadOnlyList<QueueDoctor>>> GetDoctorsForCheckInAsync(RecordActor actor)
    {
        if (actor.Role != Role.Receptionist)
            return Denied<IReadOnlyList<QueueDoctor>>("Only receptionists can check patients in.");

        var doctors = await _users.SearchByRoleAsync(Role.Doctor, null, DoctorSearchLimit);
        return QueueResult<IReadOnlyList<QueueDoctor>>.Ok(doctors.Where(d => d.IsActive)
            .Select(d => new QueueDoctor(d.Id!, d.Name)).ToList());
    }

    public async Task<QueueResult<IReadOnlyList<Appointment>>> GetAppointmentsForCheckInAsync(RecordActor actor, string doctorId)
    {
        if (actor.Role != Role.Receptionist)
            return Denied<IReadOnlyList<Appointment>>("Only receptionists can check patients in.");
        if (!ObjectId.TryParse(doctorId, out _))
            return Missing<IReadOnlyList<Appointment>>("Doctor not found.");

        var doctor = await _users.GetByIdAsync(doctorId);
        if (doctor is null || doctor.Role != Role.Doctor || !doctor.IsActive)
            return Missing<IReadOnlyList<Appointment>>("Doctor not found.");

        var localToday = _clinicTime.ToLocal(UtcNow).Date;
        var start = _clinicTime.ToUtc(localToday);
        var end = _clinicTime.ToUtc(localToday.AddDays(1));
        var appointments = await _appointments.GetForDoctorAsync(doctorId, start, end);
        return QueueResult<IReadOnlyList<Appointment>>.Ok(appointments
            .Where(a => a.IsActive && a.ClinicDate == Today &&
                a.Status == AppointmentStatus.Confirmed)
            .OrderBy(a => a.StartUtc).ToList());
    }

    public async Task<QueueResult<IReadOnlyList<QueueEntry>>> GetReceptionistQueueAsync(RecordActor actor, string doctorId)
    {
        if (actor.Role != Role.Receptionist)
            return Denied<IReadOnlyList<QueueEntry>>("Only receptionists can view the check-in queue.");
        if (!ObjectId.TryParse(doctorId, out _))
            return Missing<IReadOnlyList<QueueEntry>>("Doctor not found.");
        var doctor = await _users.GetByIdAsync(doctorId);
        if (doctor is null || doctor.Role != Role.Doctor || !doctor.IsActive)
            return Missing<IReadOnlyList<QueueEntry>>("Doctor not found.");
        var tokens = await _queue.GetQueueAsync(doctorId, Today);
        return QueueResult<IReadOnlyList<QueueEntry>>.Ok(await BuildEntriesAsync(tokens));
    }

    public async Task<QueueResult<QueueToken>> CheckInAsync(RecordActor actor, string appointmentId, bool isEmergency)
    {
        if (actor.Role != Role.Receptionist)
            return Denied<QueueToken>("Only receptionists can check patients in.");
        if (!ObjectId.TryParse(appointmentId, out _))
            return Missing<QueueToken>("Appointment not found.");

        var appointment = await _appointments.GetByIdAsync(appointmentId);
        if (appointment is null)
            return Missing<QueueToken>("This appointment is not eligible for check-in. It may already be checked in or cancelled.");
        var permission = VisitStatusPolicy.Evaluate(actor, appointment, AppointmentStatus.CheckedIn);
        if (permission != VisitTransitionDecision.Allowed)
            return permission == VisitTransitionDecision.AccessDenied
                ? Denied<QueueToken>("Only a receptionist can check in an eligible appointment.")
                : Missing<QueueToken>("This appointment is not eligible for check-in. It may already be checked in or cancelled.");

        var now = UtcNow;
        var localNow = _clinicTime.ToLocal(now);
        var localStart = _clinicTime.ToLocal(appointment.StartUtc);
        if (appointment.ClinicDate != Today || localStart.Date != localNow.Date)
        {
            var appointmentDate = appointment.ClinicDate;
            return string.CompareOrdinal(appointmentDate, Today) < 0
                ? QueueResult<QueueToken>.Fail(QueueOutcome.TooLate, "The check-in window for this clinic day has ended.")
                : Missing<QueueToken>("Only today's appointments can be checked in.");
        }

        if (localNow < localStart.AddMinutes(-CheckInEarlyMinutes))
            return QueueResult<QueueToken>.Fail(QueueOutcome.TooEarly,
                $"Check-in opens at {_clinicTime.Format(appointment.StartUtc.AddMinutes(-CheckInEarlyMinutes))}.");
        if (localNow.Date > localStart.Date || localNow >= localStart.Date.AddDays(1))
            return QueueResult<QueueToken>.Fail(QueueOutcome.TooLate, "The check-in window for this clinic day has ended.");

        var tokenNumber = await _queue.NextTokenNumberAsync(appointment.DoctorId, appointment.ClinicDate);
        var token = new QueueToken
        {
            Id = ObjectId.GenerateNewId().ToString(),
            AppointmentId = appointment.Id!,
            DoctorId = appointment.DoctorId,
            DoctorName = appointment.DoctorName,
            PatientId = appointment.PatientId,
            PatientName = appointment.PatientName,
            HospitalId = appointment.HospitalId,
            ClinicDate = appointment.ClinicDate,
            TokenNumber = tokenNumber,
            IsEmergency = isEmergency,
            Status = QueueTokenStatus.Waiting,
            CheckedInAt = now,
            CheckedInByUserId = actor.Id
        };

        var written = await _queue.CheckInAsync(token, appointment, now);
        if (written == QueueWriteResult.AlreadyCheckedIn)
            return QueueResult<QueueToken>.Fail(QueueOutcome.AlreadyCheckedIn, "This appointment has already been checked in.");
        if (written == QueueWriteResult.TransactionsUnsupported)
            return QueueResult<QueueToken>.Fail(QueueOutcome.DatabaseUnavailable,
                "Queue check-in needs MongoDB transactions. Use the Atlas cluster or a local replica set.");
        if (written != QueueWriteResult.Success)
            return Missing<QueueToken>("This appointment changed before check-in could finish.");

        await NotifyAsync(token.PatientId, "Checked in – token " + token.TokenNumber,
            $"You are checked in with {token.DoctorName}. Your token number is {token.TokenNumber}.", "/Queue/Mine");
        return QueueResult<QueueToken>.Ok(token);
    }

    public async Task<QueueResult<IReadOnlyList<QueueEntry>>> GetDoctorQueueAsync(RecordActor actor)
    {
        if (actor.Role != Role.Doctor)
            return Denied<IReadOnlyList<QueueEntry>>("Only doctors can view a doctor's queue.");
        var tokens = await _queue.GetQueueAsync(actor.Id, Today);
        return QueueResult<IReadOnlyList<QueueEntry>>.Ok(await BuildEntriesAsync(tokens));
    }

    public async Task<QueueResult<QueueEntry?>> GetPatientStatusAsync(RecordActor actor)
    {
        if (actor.Role != Role.Patient)
            return Denied<QueueEntry?>("Only patients can view their own queue status.");

        var token = await _queue.GetForPatientTodayAsync(actor.Id, Today);
        if (token is null)
            return QueueResult<QueueEntry?>.Ok(null);

        var tokens = await _queue.GetQueueAsync(token.DoctorId, token.ClinicDate);
        var entries = await BuildEntriesAsync(tokens);
        return QueueResult<QueueEntry?>.Ok(entries.FirstOrDefault(e => e.Token.Id == token.Id));
    }

    public async Task<QueueResult<bool>> SetEmergencyAsync(RecordActor actor, string tokenId, bool isEmergency)
    {
        if (actor.Role is not (Role.Doctor or Role.Receptionist))
            return Denied<bool>("Only doctors and receptionists can change emergency priority.");
        if (!ObjectId.TryParse(tokenId, out _))
            return Missing<bool>("Queue token not found.");

        var token = await _queue.GetByIdAsync(tokenId);
        if (token is null)
            return Missing<bool>("Queue token not found.");
        if (actor.Role == Role.Doctor && token.DoctorId != actor.Id)
            return Denied<bool>("You can only manage your own queue.");
        if (token.Status != QueueTokenStatus.Waiting)
            return QueueResult<bool>.Fail(QueueOutcome.NotWaiting, "Emergency priority can only change while a patient is waiting.");

        var changed = await _queue.SetEmergencyAsync(tokenId, token.DoctorId, isEmergency);
        return changed
            ? QueueResult<bool>.Ok(true)
            : QueueResult<bool>.Fail(QueueOutcome.NotWaiting, "This patient is no longer waiting.");
    }

    public async Task<QueueResult<QueueToken>> CallNextAsync(RecordActor actor)
    {
        if (VisitStatusPolicy.Evaluate(actor, AppointmentStatus.CheckedIn, true, null, actor.Id,
                AppointmentStatus.InConsultation) != VisitTransitionDecision.Allowed)
            return Denied<QueueToken>("Only the assigned doctor can start a consultation.");

        var result = await _queue.CallNextAsync(actor.Id, Today, UtcNow);
        if (result.Outcome == QueueWriteResult.TransactionsUnsupported)
            return QueueResult<QueueToken>.Fail(QueueOutcome.DatabaseUnavailable, "Calling a patient needs MongoDB transactions; use a replica set.");
        if (result.Outcome == QueueWriteResult.NotFound)
            return QueueResult<QueueToken>.Fail(QueueOutcome.NoWaitingTokens, "There are no waiting patients in your queue.");
        if (result.Outcome != QueueWriteResult.Success || result.Token is null)
            return QueueResult<QueueToken>.Fail(QueueOutcome.NotWaiting, "The queue changed. Refresh and try again.");

        await NotifyAsync(result.Token.PatientId, "Please go to " + result.Token.DoctorName,
            $"Your token {result.Token.TokenNumber} has been called. Please go to {result.Token.DoctorName}.", "/Queue/Mine");
        return QueueResult<QueueToken>.Ok(result.Token);
    }

    public async Task<QueueResult<bool>> CompleteAsync(RecordActor actor, string tokenId)
    {
        if (actor.Role != Role.Doctor)
            return Denied<bool>("Only doctors can complete a queue visit.");
        if (!ObjectId.TryParse(tokenId, out _))
            return Missing<bool>("Queue token not found.");

        var token = await _queue.GetByIdAsync(tokenId);
        if (token is null || token.DoctorId != actor.Id)
            return Missing<bool>("Queue token not found.");
        if (VisitStatusPolicy.Evaluate(actor, AppointmentStatus.InConsultation, true, token.PatientId,
                token.DoctorId, AppointmentStatus.Completed) != VisitTransitionDecision.Allowed)
            return Denied<bool>("Only the assigned doctor can complete this consultation.");
        var result = await _queue.CompleteAsync(tokenId, actor.Id, UtcNow);
        return result switch
        {
            QueueWriteResult.Success => QueueResult<bool>.Ok(true),
            QueueWriteResult.TransactionsUnsupported => QueueResult<bool>.Fail(QueueOutcome.DatabaseUnavailable, "Completing a visit needs MongoDB transactions; use a replica set."),
            _ => QueueResult<bool>.Fail(QueueOutcome.NotWaiting, "This patient is not currently called.")
        };
    }

    private async Task<IReadOnlyList<QueueEntry>> BuildEntriesAsync(IReadOnlyList<QueueToken> tokens)
    {
        var waiting = tokens.Where(t => t.Status == QueueTokenStatus.Waiting)
            .OrderByDescending(t => t.IsEmergency).ThenBy(t => t.CheckedInAt).ThenBy(t => t.TokenNumber).ToList();
        var entries = new List<QueueEntry>(tokens.Count);
        foreach (var token in tokens)
        {
            var position = token.Status == QueueTokenStatus.Waiting
                ? Math.Max(0, waiting.FindIndex(t => t.Id == token.Id))
                : 0;
            var duration = 0;
            if (position > 0)
            {
                var appointment = await _appointments.GetByIdAsync(token.AppointmentId);
                if (appointment is not null)
                    duration = Math.Max(1, (int)Math.Ceiling((appointment.EndUtc - appointment.StartUtc).TotalMinutes));
            }
            entries.Add(new QueueEntry(token, position, position * duration, _clinicTime.Format(token.CheckedInAt)));
        }
        return entries.OrderBy(e => e.Token.Status == QueueTokenStatus.Waiting ? 0 : 1)
            .ThenBy(e => e.Token.Status == QueueTokenStatus.Waiting ? e.Position : int.MaxValue)
            .ThenBy(e => e.Token.TokenNumber).ToList();
    }

    private async Task NotifyAsync(string patientId, string title, string message, string url)
    {
        try
        {
            await _notifications.SendAsync(patientId, NotificationCategory.Queue, title, message, url);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Queue notification could not be sent to patient {PatientId}.", patientId);
        }
    }

    private static QueueResult<T> Denied<T>(string message) => QueueResult<T>.Fail(QueueOutcome.AccessDenied, message);
    private static QueueResult<T> Missing<T>(string message) => QueueResult<T>.Fail(QueueOutcome.NotFound, message);
}
