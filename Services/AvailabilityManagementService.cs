using System.Globalization;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;

namespace MediTrack.Web.Services;

public enum AvailabilityManagementOutcome
{
    Success, NotFound, NotApproved, Invalid, Conflict
}

public sealed record AvailabilityManagementResult(
    AvailabilityManagementOutcome Outcome,
    string? Message = null,
    AvailabilityTemplate? Template = null)
{
    public bool Succeeded => Outcome == AvailabilityManagementOutcome.Success;
}

public interface IAvailabilityManagementService
{
    Task<AvailabilityManagementResult> CreateAsync(string doctorId, AvailabilityTemplate template);
    Task<AvailabilityManagementResult> UpdateAsync(string doctorId, AvailabilityTemplate template);
    Task<AvailabilityManagementResult> SetActiveAsync(string doctorId, string templateId, bool isActive);
}

public sealed class AvailabilityManagementService : IAvailabilityManagementService
{
    private readonly IDoctorProfileRepository _doctors;
    private readonly IAvailabilityTemplateRepository _templates;
    private readonly IHospitalRepository _hospitals;
    private readonly TimeProvider _clock;

    public AvailabilityManagementService(
        IDoctorProfileRepository doctors,
        IAvailabilityTemplateRepository templates,
        IHospitalRepository hospitals,
        TimeProvider clock)
    {
        _doctors = doctors;
        _templates = templates;
        _hospitals = hospitals;
        _clock = clock;
    }

    public async Task<AvailabilityManagementResult> CreateAsync(string doctorId, AvailabilityTemplate template)
    {
        var gate = await CheckDoctorAsync(doctorId);
        if (gate is not null) return gate;

        var validation = await ValidateAsync(doctorId, template, null);
        if (validation is not null) return validation;

        template.Id = ObjectId.GenerateNewId().ToString();
        template.DoctorId = doctorId;
        template.CreatedAt = _clock.GetUtcNow().UtcDateTime;
        template.UpdatedAt = template.CreatedAt;
        await _templates.CreateAsync(template);
        return new(AvailabilityManagementOutcome.Success, "Weekly availability created.", template);
    }

    public async Task<AvailabilityManagementResult> UpdateAsync(string doctorId, AvailabilityTemplate template)
    {
        var gate = await CheckDoctorAsync(doctorId);
        if (gate is not null) return gate;
        if (!ObjectId.TryParse(template.Id, out _))
            return new(AvailabilityManagementOutcome.NotFound, "Availability template was not found.");

        var existing = await _templates.GetByIdAsync(template.Id!);
        if (existing is null || existing.DoctorId != doctorId)
            return new(AvailabilityManagementOutcome.NotFound, "Availability template was not found.");

        var validation = await ValidateAsync(doctorId, template, template.Id);
        if (validation is not null) return validation;

        template.DoctorId = doctorId;
        template.CreatedAt = existing.CreatedAt;
        template.UpdatedAt = _clock.GetUtcNow().UtcDateTime;
        await _templates.ReplaceAsync(template);
        return new(AvailabilityManagementOutcome.Success, "Weekly availability updated.", template);
    }

    public async Task<AvailabilityManagementResult> SetActiveAsync(string doctorId, string templateId, bool isActive)
    {
        var gate = await CheckDoctorAsync(doctorId);
        if (gate is not null) return gate;
        if (!ObjectId.TryParse(templateId, out _))
            return new(AvailabilityManagementOutcome.NotFound, "Availability template was not found.");

        var template = await _templates.GetByIdAsync(templateId);
        if (template is null || template.DoctorId != doctorId)
            return new(AvailabilityManagementOutcome.NotFound, "Availability template was not found.");

        if (isActive)
        {
            var validation = await ValidateAsync(doctorId, template, template.Id);
            if (validation is not null) return validation;
        }

        template.IsActive = isActive;
        template.UpdatedAt = _clock.GetUtcNow().UtcDateTime;
        await _templates.ReplaceAsync(template);
        return new(AvailabilityManagementOutcome.Success,
            isActive ? "Availability activated." : "Availability deactivated.", template);
    }

    private async Task<AvailabilityManagementResult?> CheckDoctorAsync(string doctorId)
    {
        var doctor = await _doctors.GetByUserIdAsync(doctorId);
        if (doctor is null) return new(AvailabilityManagementOutcome.NotFound, "Doctor profile was not found.");
        if (doctor.VerificationStatus != DoctorVerificationStatus.Approved)
            return new(AvailabilityManagementOutcome.NotApproved, "Only approved doctors can manage and publish availability.");
        return null;
    }

    private async Task<AvailabilityManagementResult?> ValidateAsync(
        string doctorId, AvailabilityTemplate template, string? excludedTemplateId)
    {
        if (!ObjectId.TryParse(template.HospitalId, out _))
            return new(AvailabilityManagementOutcome.Invalid, "Select a valid hospital.");
        var hospital = await _hospitals.GetByIdAsync(template.HospitalId);
        if (hospital is null || !hospital.IsActive)
            return new(AvailabilityManagementOutcome.Invalid, "The selected hospital is unavailable.");

        if (!Enum.IsDefined(template.DayOfWeek))
            return new(AvailabilityManagementOutcome.Invalid, "Select a valid weekday.");
        if (!TimeOnly.TryParseExact(template.StartTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ||
            !TimeOnly.TryParseExact(template.EndTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) ||
            start >= end)
            return new(AvailabilityManagementOutcome.Invalid, "Start and end times must be valid HH:mm values, with end after start.");
        if (template.SlotDurationMinutes is < 5 or > 240)
            return new(AvailabilityManagementOutcome.Invalid, "Slot duration must be between 5 and 240 minutes.");
        if ((end - start).TotalMinutes < template.SlotDurationMinutes)
            return new(AvailabilityManagementOutcome.Invalid, "Working hours must fit at least one complete appointment slot.");

        var parsedBreaks = new List<(TimeOnly Start, TimeOnly End)>();
        foreach (var item in template.Breaks ?? [])
        {
            if (!TimeOnly.TryParseExact(item.StartTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var breakStart) ||
                !TimeOnly.TryParseExact(item.EndTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var breakEnd) ||
                breakStart >= breakEnd || breakStart < start || breakEnd > end)
                return new(AvailabilityManagementOutcome.Invalid, "Each break must be a valid HH:mm range inside working hours.");
            if (parsedBreaks.Any(b => breakStart < b.End && breakEnd > b.Start))
                return new(AvailabilityManagementOutcome.Invalid, "Break periods cannot overlap.");
            parsedBreaks.Add((breakStart, breakEnd));
        }

        if (template.IsActive)
        {
            var existing = await _templates.GetActiveByDoctorAsync(doctorId);
            foreach (var other in existing.Where(t => t.Id != excludedTemplateId && t.DayOfWeek == template.DayOfWeek))
            {
                if (!TimeOnly.TryParseExact(other.StartTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var otherStart) ||
                    !TimeOnly.TryParseExact(other.EndTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var otherEnd))
                    continue;

                if (start < otherEnd && end > otherStart)
                {
                    var otherHospital = await _hospitals.GetByIdAsync(other.HospitalId);
                    var where = otherHospital?.Name ?? "another hospital";
                    return new(AvailabilityManagementOutcome.Conflict,
                        $"This schedule overlaps your {other.DayOfWeek} {other.StartTime}–{other.EndTime} schedule at {where}. A doctor cannot be in two places at the same time.");
                }
            }
        }

        return null;
    }
}
