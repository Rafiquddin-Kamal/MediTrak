using System.Globalization;
using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;

namespace MediTrack.Web.Services;

public enum AvailabilityOutcome
{
    Success,
    NotFound,
    AccessDenied,
    NotApproved,
    InvalidTemplate,
    NoActiveTemplates
}

public sealed record AvailabilityResult(
    AvailabilityOutcome Outcome,
    int CreatedCount = 0,
    int SkippedConflictCount = 0,
    string? Message = null,
    int AlreadyExistedCount = 0)
{
    public bool Succeeded => Outcome == AvailabilityOutcome.Success;
}

/// <summary>F1 business rules: approved-doctor gate, clinic-local weekly schedules, breaks and idempotent slot generation.</summary>
public interface IAvailabilityService
{
    Task<AvailabilityResult> GenerateSlotsAsync(string doctorId);
}

public sealed class AvailabilityService : IAvailabilityService
{
    public const int GenerationHorizonDays = 14;
    private const string TimeFormat = "HH:mm";

    private readonly IUserRepository _users;
    private readonly IDoctorProfileRepository _doctors;
    private readonly IAvailabilityTemplateRepository _templates;
    private readonly ISlotRepository _slots;
    private readonly IDoctorLeaveRepository _leave;
    private readonly ClinicTime _clinicTime;
    private readonly TimeProvider _clock;

    public AvailabilityService(
        IUserRepository users,
        IDoctorProfileRepository doctors,
        IAvailabilityTemplateRepository templates,
        ISlotRepository slots,
        IDoctorLeaveRepository leave,
        ClinicTime clinicTime,
        TimeProvider clock)
    {
        _users = users;
        _doctors = doctors;
        _templates = templates;
        _slots = slots;
        _leave = leave;
        _clinicTime = clinicTime;
        _clock = clock;
    }

    public async Task<AvailabilityResult> GenerateSlotsAsync(string doctorId)
    {
        if (!ObjectId.TryParse(doctorId, out _))
            return new(AvailabilityOutcome.NotFound, Message: "Doctor account was not found.");

        var user = await _users.GetByIdAsync(doctorId);
        var doctor = await _doctors.GetByUserIdAsync(doctorId);
        if (user is null || user.Role != Role.Doctor || doctor is null)
            return new(AvailabilityOutcome.NotFound, Message: "Doctor account or profile was not found.");
        if (!user.IsActive)
            return new(AvailabilityOutcome.AccessDenied, Message: "This doctor account is inactive.");
        if (doctor.VerificationStatus != DoctorVerificationStatus.Approved)
            return new(AvailabilityOutcome.NotApproved, Message: "Only approved doctors can publish appointment slots.");

        var templates = await _templates.GetActiveByDoctorAsync(doctorId);
        if (templates.Count == 0)
            return new(AvailabilityOutcome.NoActiveTemplates, Message: "There are no active availability templates to generate from.");

        foreach (var template in templates)
        {
            var validation = ValidateTemplate(template);
            if (validation is not null)
                return new(AvailabilityOutcome.InvalidTemplate, Message: validation);
        }

        var nowUtc = _clock.GetUtcNow().UtcDateTime;
        var nowLocal = _clinicTime.ToLocal(nowUtc);
        var firstDate = nowLocal.Date;
        var endDateExclusive = firstDate.AddDays(GenerationHorizonDays);
        var fromUtc = _clinicTime.ToUtc(firstDate);
        var toUtc = _clinicTime.ToUtc(endDateExclusive);
        var occupied = await _slots.GetOverlappingAsync(doctorId, fromUtc, toUtc);
        var leavePeriods = await _leave.GetOverlappingLeavePeriodsAsync(doctorId, fromUtc, toUtc);
        var planned = new List<Slot>();
        var conflicts = 0;
        var alreadyExisted = 0;
        var skippedLeave = 0;

        for (var offset = 0; offset < GenerationHorizonDays; offset++)
        {
            var date = firstDate.AddDays(offset);
            foreach (var template in templates.Where(t => t.DayOfWeek == date.DayOfWeek))
            {
                var workStart = ParseLocal(date, template.StartTime);
                var workEnd = ParseLocal(date, template.EndTime);
                var breaks = template.Breaks.Select(b => (Start: ParseLocal(date, b.StartTime), End: ParseLocal(date, b.EndTime))).ToList();

                for (var localStart = workStart; localStart.AddMinutes(template.SlotDurationMinutes) <= workEnd; localStart = localStart.AddMinutes(template.SlotDurationMinutes))
                {
                    var localEnd = localStart.AddMinutes(template.SlotDurationMinutes);
                    if (localStart <= nowLocal) continue;
                    if (breaks.Any(b => localStart < b.End && localEnd > b.Start)) continue;

                    var startUtc = _clinicTime.ToUtc(localStart);
                    var endUtc = _clinicTime.ToUtc(localEnd);
                    if (leavePeriods.Any(period => startUtc < period.EndUtc && endUtc > period.StartUtc))
                    {
                        skippedLeave++;
                        continue;
                    }
                    // The same slot from the same template was generated by an earlier run: not a conflict.
                    if (occupied.Any(s => s.StartUtc == startUtc && s.EndUtc == endUtc &&
                                          s.AvailabilityTemplateId == template.Id))
                    {
                        alreadyExisted++;
                        continue;
                    }

                    if (occupied.Any(s => startUtc < s.EndUtc && endUtc > s.StartUtc) ||
                        planned.Any(s => startUtc < s.EndUtc && endUtc > s.StartUtc))
                    {
                        conflicts++;
                        continue;
                    }

                    planned.Add(new Slot
                    {
                        DoctorId = doctorId,
                        HospitalId = template.HospitalId,
                        AvailabilityTemplateId = template.Id!,
                        StartUtc = startUtc,
                        EndUtc = endUtc,
                        Status = SlotStatus.Open,
                        CreatedAt = nowUtc
                    });
                }
            }
        }

        var created = await _slots.InsertIfAbsentAsync(planned);
        var message = $"Generated {created} new slot(s).";
        if (alreadyExisted > 0) message += $" {alreadyExisted} slot(s) already existed.";
        if (conflicts > 0) message += $" {conflicts} slot(s) were skipped because they overlap another schedule.";
        if (skippedLeave > 0) message += $" {skippedLeave} slot(s) were skipped because the doctor reported leave.";
        return new(AvailabilityOutcome.Success, created, conflicts, message, alreadyExisted);
    }

    private static string? ValidateTemplate(AvailabilityTemplate template)
    {
        if (!ObjectId.TryParse(template.Id, out _) || !ObjectId.TryParse(template.HospitalId, out _))
            return "An active availability template has an invalid ID or hospital ID.";
        if (!Enum.IsDefined(template.DayOfWeek))
            return "An availability template has an invalid day of the week.";
        if (!TryTime(template.StartTime, out var start) || !TryTime(template.EndTime, out var end) || start >= end)
            return "Availability start and end times must be valid HH:mm values, with end after start.";
        if (template.SlotDurationMinutes is < 5 or > 240)
            return "Slot duration must be between 5 and 240 minutes.";

        var parsedBreaks = new List<(TimeSpan Start, TimeSpan End)>();
        foreach (var item in template.Breaks ?? [])
        {
            if (!TryTime(item.StartTime, out var breakStart) || !TryTime(item.EndTime, out var breakEnd) ||
                breakStart >= breakEnd || breakStart < start || breakEnd > end)
                return "Every break must be a valid time range inside the working hours.";
            if (parsedBreaks.Any(b => breakStart < b.End && breakEnd > b.Start))
                return "Break periods in one template cannot overlap.";
            parsedBreaks.Add((breakStart, breakEnd));
        }
        return null;
    }

    private static bool TryTime(string? value, out TimeSpan time)
    {
        if (TimeOnly.TryParseExact(
                value,
                TimeFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsed))
        {
            time = parsed.ToTimeSpan();
            return true;
        }

        time = default;
        return false;
    }

    private static DateTime ParseLocal(DateTime date, string value)
    {
        var clockTime = TimeOnly.ParseExact(
            value,
            TimeFormat,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None);

        return DateTime.SpecifyKind(date.Date.Add(clockTime.ToTimeSpan()), DateTimeKind.Unspecified);
    }
}
