using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;

namespace MediTrack.Web.Services;

/// <summary>NoShowRate is null when no visit in the range has finished, because there is nothing to divide by.</summary>
public record AnalyticsReport(
    DateOnly From,
    DateOnly To,
    int TotalAppointments,
    int CancelledAppointments,
    int FinishedVisits,
    int NoShows,
    decimal? NoShowRate,
    IReadOnlyList<DepartmentCount> Departments,
    IReadOnlyList<HourCount> Hours,
    int? PeakHour,
    IReadOnlyList<MedicineCount> TopMedicines);

/// <summary>F20 – Analytics &amp; Reporting Dashboard.</summary>
public interface IAnalyticsService
{
    /// <summary>Both dates are clinic-local and included. A missing date gives the last 30 days.</summary>
    Task<PharmacyResult<AnalyticsReport>> GetReportAsync(RecordActor actor, DateOnly? from, DateOnly? to);
}

/// <summary>
/// F20 business rules:
///  - only admins see the figures, which are totals and never name a patient;
///  - the range is in clinic dates, both end dates included, and the end cannot be before the start;
///  - no-show rate = no-shows / (completed + no-shows): cancelled and upcoming visits say nothing about attendance;
///  - departments and peak hours count every appointment that was not cancelled, by its start time in Dhaka;
///  - top medicines are ranked by the number of prescriptions, latest versions only.
/// </summary>
public class AnalyticsService : IAnalyticsService
{
    public const int DefaultDays = 30;
    public const int TopMedicineCount = 10;
    private const int FirstYear = 2000;
    private const int LastYear = 2100;

    private readonly IAnalyticsRepository _analytics;
    private readonly TimeProvider _time;
    private readonly ClinicTime _clinicTime;

    public AnalyticsService(IAnalyticsRepository analytics, TimeProvider time, ClinicTime clinicTime)
    {
        _analytics = analytics;
        _time = time;
        _clinicTime = clinicTime;
    }

    public async Task<PharmacyResult<AnalyticsReport>> GetReportAsync(RecordActor actor, DateOnly? from, DateOnly? to)
    {
        if (actor.Role != Role.Admin)
            return Fail(PharmacyOutcome.AccessDenied, "Only admins can see the reports.");

        var end = to ?? from?.AddDays(from.Value.Year < LastYear ? DefaultDays - 1 : 0) ?? DateOnly.FromDateTime(_clinicTime.ToLocal(_time.GetUtcNow().UtcDateTime));
        if (end.Year is < FirstYear or > LastYear || from?.Year is < FirstYear or > LastYear)
            return Fail(PharmacyOutcome.Invalid, $"Choose dates between {FirstYear} and {LastYear}.");
        var start = from ?? end.AddDays(1 - DefaultDays);
        if (end < start)
            return Fail(PharmacyOutcome.Invalid, "The end date cannot be before the start date.");

        // Local midnight at the start of the first day, to local midnight after the last day.
        var fromUtc = _clinicTime.ToUtc(start.ToDateTime(TimeOnly.MinValue));
        var toUtc = _clinicTime.ToUtc(end.AddDays(1).ToDateTime(TimeOnly.MinValue));

        var statuses = await _analytics.CountByStatusAsync(fromUtc, toUtc);
        var hours = await _analytics.CountByHourAsync(fromUtc, toUtc, _clinicTime.Zone.GetUtcOffset(fromUtc));
        var noShows = statuses.GetValueOrDefault(AppointmentStatus.NoShow);
        var finished = statuses.GetValueOrDefault(AppointmentStatus.Completed) + noShows;

        return PharmacyResult<AnalyticsReport>.Ok(new AnalyticsReport(
            start, end,
            statuses.Values.Sum(),
            statuses.GetValueOrDefault(AppointmentStatus.Cancelled),
            finished,
            noShows,
            finished == 0 ? null : (decimal)noShows / finished,
            await _analytics.CountByDepartmentAsync(fromUtc, toUtc),
            hours,
            hours.OrderByDescending(h => h.Appointments).ThenBy(h => h.Hour).FirstOrDefault()?.Hour,
            await _analytics.TopMedicinesAsync(fromUtc, toUtc, TopMedicineCount)));
    }

    private static PharmacyResult<AnalyticsReport> Fail(PharmacyOutcome outcome, string message) => PharmacyResult<AnalyticsReport>.Fail(outcome, message);
}
