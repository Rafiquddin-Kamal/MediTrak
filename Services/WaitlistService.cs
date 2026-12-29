using System.Globalization;
using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;

namespace MediTrack.Web.Services;

/// <summary>
/// F5 – every waitlist rule:
/// 1. a patient waits for one doctor on one Dhaka day, only while that day has slots but none open;
/// 2. a freed slot is held for the first eligible patient in line for 15 minutes; ineligible patients are skipped but keep their place;
/// 3. accepting must happen before the hold ends, follows F2's booking rules and books in one transaction;
/// 4. a declined or unanswered offer leaves the line, and the slot passes to the next patient;
/// 5. with nobody left, or too little time before the slot starts for a full hold, the slot reopens for everyone.
/// </summary>
public sealed class WaitlistService : IWaitlistService
{
    public const int HistoryLimit = 50;
    private const string PageUrl = "/Waitlist";

    private readonly IWaitlistRepository _waitlist;
    private readonly ISlotRepository _slots;
    private readonly IUserRepository _users;
    private readonly IAppointmentRepository _appointments;
    private readonly BookingRules _rules;
    private readonly INotificationService _notifications;
    private readonly ClinicTime _clinicTime;
    private readonly TimeProvider _clock;
    private readonly ILogger<WaitlistService> _logger;

    public WaitlistService(IWaitlistRepository waitlist, ISlotRepository slots, IUserRepository users,
        IAppointmentRepository appointments, BookingRules rules, INotificationService notifications,
        ClinicTime clinicTime, TimeProvider clock, ILogger<WaitlistService> logger)
    {
        _waitlist = waitlist;
        _slots = slots;
        _users = users;
        _appointments = appointments;
        _rules = rules;
        _notifications = notifications;
        _clinicTime = clinicTime;
        _clock = clock;
        _logger = logger;
    }

    private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

    // ------------------------------------------------------------------ patient actions

    public async Task<AppointmentResult<WaitlistEntry>> JoinAsync(RecordActor actor, string doctorId, string clinicDate)
    {
        if (actor.Role != Role.Patient)
            return Fail<WaitlistEntry>(AppointmentOutcome.AccessDenied, "Only patients can join a waitlist.");
        var patient = await GetActivePatientAsync(actor.Id);
        if (patient is null)
            return Fail<WaitlistEntry>(AppointmentOutcome.NotFound, "Patient not found.");

        var now = UtcNow;
        var today = DateOnly.FromDateTime(_clinicTime.ToLocal(now));
        if (!DateOnly.TryParseExact(clinicDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
            date < today || date > today.AddDays(AppointmentService.BookingWindowDays))
            return Fail<WaitlistEntry>(AppointmentOutcome.Invalid,
                $"Choose a day from today up to {AppointmentService.BookingWindowDays} days ahead.");

        var doctor = await _rules.GetBookableDoctorAsync(doctorId);
        if (!doctor.Succeeded)
            return Fail<WaitlistEntry>(doctor.Outcome, doctor.Message!);
        if (await _rules.GetBlockMessageAsync(actor.Id, now) is { } blocked)
            return Fail<WaitlistEntry>(AppointmentOutcome.PatientBlocked, blocked);

        var slots = await GetFutureSlotsAsync(doctorId, date, now);
        if (slots.Count == 0)
            return Fail<WaitlistEntry>(AppointmentOutcome.Invalid, $"{doctor.Value!.Name} has no appointments left on that day.");
        if (slots.Any(s => s.Status == SlotStatus.Open))
            return Fail<WaitlistEntry>(AppointmentOutcome.Invalid, "This day still has open slots. Please book one of them.");
        if (await _appointments.HasActiveOnDayAsync(actor.Id, doctorId, clinicDate))
            return Fail<WaitlistEntry>(AppointmentOutcome.AlreadyBookedThatDay,
                $"You already have an appointment with {doctor.Value!.Name} on that day.");

        var entry = new WaitlistEntry
        {
            Id = ObjectId.GenerateNewId().ToString(), PatientId = actor.Id, DoctorId = doctorId,
            DoctorName = doctor.Value!.Name, ClinicDate = clinicDate, Status = WaitlistStatus.Waiting, IsActive = true, JoinedAt = now
        };
        if (!await _waitlist.AddAsync(entry))
            return Fail<WaitlistEntry>(AppointmentOutcome.AlreadyOnWaitlist, "You are already on the waitlist for this doctor and day.");

        // A slot freed just before the entry was saved was not held for anyone: send the patient to book it instead of waiting.
        if ((await GetFutureSlotsAsync(doctorId, date, now)).Any(s => s.Status == SlotStatus.Open) &&
            await _waitlist.TryEndAsync(entry, WaitlistStatus.Left, now))
            return Fail<WaitlistEntry>(AppointmentOutcome.Invalid, "A slot has just opened on this day. Please book it now.");

        return AppointmentResult<WaitlistEntry>.Ok(entry);
    }

    public async Task<AppointmentResult<IReadOnlyList<WaitlistItem>>> GetMineAsync(RecordActor actor)
    {
        if (actor.Role != Role.Patient)
            return Fail<IReadOnlyList<WaitlistItem>>(AppointmentOutcome.AccessDenied, "Only patients have a waitlist.");

        var now = UtcNow;
        var items = new List<WaitlistItem>();
        foreach (var entry in await _waitlist.GetForPatientAsync(actor.Id, HistoryLimit))
        {
            int? position = null;
            if (entry.Status == WaitlistStatus.Waiting)
            {
                var index = (await _waitlist.GetWaitingAsync(entry.DoctorId, entry.ClinicDate)).FindIndex(e => e.Id == entry.Id);
                position = index < 0 ? null : index + 1;
            }
            items.Add(new WaitlistItem(entry, position, HasRunningOffer(entry, now)));
        }
        return AppointmentResult<IReadOnlyList<WaitlistItem>>.Ok(items);
    }

    public async Task<AppointmentResult<Appointment>> AcceptAsync(RecordActor actor, string entryId)
    {
        var found = await GetOwnEntryAsync(actor, entryId);
        if (!found.Succeeded)
            return Fail<Appointment>(found.Outcome, found.Message!);
        var entry = found.Value!;
        var now = UtcNow;

        if (entry.Status is not (WaitlistStatus.Offered or WaitlistStatus.Expired))
            return Fail<Appointment>(AppointmentOutcome.Invalid, "There is no open offer to accept.");
        if (!HasRunningOffer(entry, now))
            return OfferExpired();

        var patient = await GetActivePatientAsync(actor.Id);
        if (patient is null)
            return Fail<Appointment>(AppointmentOutcome.NotFound, "Patient not found.");
        var slot = await _slots.GetByIdAsync(entry.OfferedSlotId!);
        if (slot is null || slot.Status != SlotStatus.Held || slot.StartUtc <= now)
            return Fail<Appointment>(AppointmentOutcome.SlotUnavailable, "The offered slot is no longer available.");

        var doctor = await _rules.CheckAsync(actor, patient, slot, now);
        if (!doctor.Succeeded)
            return Fail<Appointment>(doctor.Outcome, doctor.Message!);

        var appointment = await _rules.CreateAppointmentAsync(actor, patient, doctor.Value!, slot, now);
        switch (await _waitlist.AcceptAsync(entry.Id!, appointment, now))
        {
            case BookingWriteResult.Booked:
                var when = _clinicTime.Format(appointment.StartUtc);
                await TryNotifyAsync(appointment.PatientId, "Appointment booked",
                    $"Your appointment with {appointment.DoctorName} at {appointment.HospitalName} is booked for {when}. {ReminderService.ConfirmationNote(appointment, _clinicTime)}", "/Appointment/Mine");
                await TryNotifyAsync(appointment.DoctorId, "New appointment",
                    $"{appointment.PatientName} booked an appointment at {appointment.HospitalName} for {when} from the waitlist.", "/Appointment/Schedule");
                return AppointmentResult<Appointment>.Ok(appointment);
            case BookingWriteResult.DuplicateDay:
                return Fail<Appointment>(AppointmentOutcome.AlreadyBookedThatDay,
                    "An appointment with this doctor on this day was booked a moment ago. Only one booking per doctor per day is allowed.");
            case BookingWriteResult.TransactionsUnsupported:
                return Fail<Appointment>(AppointmentOutcome.DatabaseUnavailable,
                    "Booking needs MongoDB transactions, which require a replica set (see README section 2).");
            default:
                return Fail<Appointment>(AppointmentOutcome.SlotUnavailable, "The offered slot is no longer available.");
        }
    }

    public async Task<AppointmentResult<WaitlistEntry>> LeaveAsync(RecordActor actor, string entryId)
    {
        var found = await GetOwnEntryAsync(actor, entryId);
        if (!found.Succeeded)
            return found;
        var entry = found.Value!;
        var now = UtcNow;

        if (!entry.IsActive)
            return Fail<WaitlistEntry>(AppointmentOutcome.Invalid, "You are no longer on this waitlist.");

        var offered = entry.Status == WaitlistStatus.Offered;
        if (!await _waitlist.TryEndAsync(entry, offered ? WaitlistStatus.Declined : WaitlistStatus.Left, now))
            return Fail<WaitlistEntry>(AppointmentOutcome.Invalid, "Your waitlist entry has just changed. Refresh and try again.");

        // If the app stops here, the hold simply runs out and the worker passes the slot on.
        if (offered && await _slots.EndHoldAsync(entry.OfferedSlotId!, entry.OfferExpiresAt!.Value, now))
            await AllocateFreedSlotAsync(entry.OfferedSlotId!);
        return AppointmentResult<WaitlistEntry>.Ok(entry);
    }

    // ------------------------------------------------------------------ allocation

    public async Task AllocateFreedSlotAsync(string slotId)
    {
        try
        {
            await AllocateAsync(slotId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Slot {SlotId} could not be offered to the waitlist; the worker will retry.", slotId);
        }
    }

    /// <summary>Handles a Held slot whose hold is over. Returns true if the slot was passed on or reopened.</summary>
    private async Task<bool> AllocateAsync(string slotId)
    {
        var now = UtcNow;
        if (await _waitlist.GetOfferForSlotAsync(slotId) is { } previous)
        {
            if (HasRunningOffer(previous, now))
                return false;
            if (await _waitlist.TryEndAsync(previous, WaitlistStatus.Expired, now))
                await TryNotifyAsync(previous.PatientId, "Waitlist offer expired",
                    $"You did not accept the slot with {previous.DoctorName} on {_clinicTime.Format(previous.OfferStartUtc!.Value)} in time, so you have left that waitlist. You can join it again.",
                    PageUrl);
        }

        var slot = await _slots.GetByIdAsync(slotId);
        if (slot is not { Status: SlotStatus.Held, HeldUntil: { } heldUntil } || heldUntil > now)
            return false;

        if (WaitlistEntry.CanBeOffered(slot.StartUtc, now))
        {
            var hospitalName = await _rules.HospitalNameAsync(slot.HospitalId);
            var expiresAt = now + WaitlistEntry.HoldDuration;
            foreach (var entry in await _waitlist.GetWaitingAsync(slot.DoctorId, _rules.ClinicDateOf(slot)))
            {
                // Skipped patients (blocked, overlapping visit, inactive account) stay Waiting and keep their place.
                var patient = await GetActivePatientAsync(entry.PatientId);
                if (patient is null) continue;
                var actor = new RecordActor(patient.Id!, patient.Name, Role.Patient);
                if (!(await _rules.CheckAsync(actor, patient, slot, now)).Succeeded) continue;

                var result = await _waitlist.OfferAsync(entry.Id!, slot, hospitalName, expiresAt, now);
                if (result == WaitlistOfferResult.EntryUnavailable) continue;
                if (result != WaitlistOfferResult.Offered) return false;

                await TryNotifyAsync(entry.PatientId, "Waitlist: a slot is available",
                    $"A slot with {entry.DoctorName} at {hospitalName} on {_clinicTime.Format(slot.StartUtc)} is held for you until {_clinicTime.Format(expiresAt)}. Accept it before then, or it goes to the next patient.",
                    PageUrl);
                return true;
            }
        }

        return await _slots.ReopenHeldAsync(slotId, heldUntil);
    }

    public async Task CloseDayAsync(string doctorId, string clinicDate, string reason)
    {
        try
        {
            foreach (var entry in await _waitlist.GetActiveForDayAsync(doctorId, clinicDate))
                if (await _waitlist.TryEndAsync(entry, WaitlistStatus.Closed, UtcNow))
                    await TryNotifyAsync(entry.PatientId, "Waitlist closed", $"{reason} Your place on the waitlist for that day has ended.", PageUrl);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not close the waitlist of doctor {DoctorId} on {ClinicDate}.", doctorId, clinicDate);
        }
    }

    public async Task ReturnRemovedOffersAsync(string? doctorId)
    {
        try
        {
            foreach (var entry in await _waitlist.GetOfferedAsync(doctorId))
            {
                // An offer and its hold always change together, so an offered slot that is not Held was removed.
                // If the patient accepted meanwhile, the entry is no longer Offered and the update below does nothing.
                var slot = await _slots.GetByIdAsync(entry.OfferedSlotId!);
                if (slot?.Status == SlotStatus.Held) continue;
                if (await _waitlist.ReturnToWaitingAsync(entry, UtcNow))
                    await TryNotifyAsync(entry.PatientId, "Waitlist offer withdrawn",
                        $"{entry.DoctorName} removed the slot on {_clinicTime.Format(entry.OfferStartUtc!.Value)}. You keep your place on the waitlist.", PageUrl);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not check waitlist offers for removed slots.");
        }
    }

    public async Task<int> ProcessHoldsAsync(CancellationToken cancellationToken = default)
    {
        var processed = 0;
        foreach (var slot in await _slots.GetLapsedHoldsAsync(UtcNow))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (await AllocateAsync(slot.Id!)) processed++;
            }
            catch (Exception ex)
            {
                // One bad slot must not stop the others; it is retried on the next pass.
                _logger.LogWarning(ex, "Could not pass on held slot {SlotId}.", slot.Id);
            }
        }

        await ReturnRemovedOffersAsync(null);
        var now = UtcNow;
        await _waitlist.CloseWaitingBeforeAsync(Appointment.ToClinicDate(_clinicTime.ToLocal(now)), now);
        return processed;
    }

    // ------------------------------------------------------------------ helpers

    private static bool HasRunningOffer(WaitlistEntry entry, DateTime now) =>
        entry.Status == WaitlistStatus.Offered && entry.OfferExpiresAt > now;

    private static AppointmentResult<Appointment> OfferExpired() =>
        Fail<Appointment>(AppointmentOutcome.OfferExpired, "This offer has expired: a slot is held for 15 minutes. You can join the waitlist again.");

    private async Task<User?> GetActivePatientAsync(string id) =>
        await _users.GetByIdAsync(id) is { Role: Role.Patient, IsActive: true } patient ? patient : null;

    private async Task<AppointmentResult<WaitlistEntry>> GetOwnEntryAsync(RecordActor actor, string entryId)
    {
        if (actor.Role != Role.Patient)
            return Fail<WaitlistEntry>(AppointmentOutcome.AccessDenied, "Only patients can answer waitlist offers.");
        var entry = ObjectId.TryParse(entryId, out _) ? await _waitlist.GetByIdAsync(entryId) : null;
        if (entry is null)
            return Fail<WaitlistEntry>(AppointmentOutcome.NotFound, "Waitlist entry not found.");
        return entry.PatientId == actor.Id
            ? AppointmentResult<WaitlistEntry>.Ok(entry)
            : Fail<WaitlistEntry>(AppointmentOutcome.AccessDenied, "You can only manage your own waitlist entries.");
    }

    /// <summary>The doctor's Open, Held and Booked slots of that Dhaka day that have not started.</summary>
    private Task<List<Slot>> GetFutureSlotsAsync(string doctorId, DateOnly date, DateTime now)
    {
        var dayStart = _clinicTime.ToUtc(date.ToDateTime(TimeOnly.MinValue));
        var dayEnd = _clinicTime.ToUtc(date.AddDays(1).ToDateTime(TimeOnly.MinValue));
        return _slots.GetVisibleForDoctorAsync(doctorId, now > dayStart ? now : dayStart.AddTicks(-1), dayEnd);
    }

    private static AppointmentResult<T> Fail<T>(AppointmentOutcome outcome, string message) =>
        AppointmentResult<T>.Fail(outcome, message);

    private async Task TryNotifyAsync(string recipientId, string title, string message, string actionUrl)
    {
        try { await _notifications.SendAsync(recipientId, NotificationCategory.Appointment, title, message, actionUrl); }
        catch (Exception ex) { _logger.LogWarning(ex, "Waitlist notification {Title} could not be sent.", title); }
    }
}
