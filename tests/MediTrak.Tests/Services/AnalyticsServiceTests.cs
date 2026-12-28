using System.Text;
using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using NSubstitute;

namespace MediTrack.Tests.Services;

public class AnalyticsServiceTests
{
    private static readonly RecordActor Admin = Sample.ActorWith(Role.Admin);
    private readonly IAnalyticsRepository _repository = Substitute.For<IAnalyticsRepository>();
    private readonly AnalyticsService _service;

    public AnalyticsServiceTests()
    {
        _service = new AnalyticsService(_repository, new FixedClock(Sample.Now), new ClinicTime("Asia/Dhaka"));
        _repository.CountByStatusAsync(default, default).ReturnsForAnyArgs(new Dictionary<AppointmentStatus, int>());
        _repository.CountByDepartmentAsync(default, default).ReturnsForAnyArgs([]);
        _repository.CountByHourAsync(default, default, default).ReturnsForAnyArgs([]);
        _repository.TopMedicinesAsync(default, default, default).ReturnsForAnyArgs([]);
    }

    private static DateTime Utc(int y, int m, int d, int h) => new(y, m, d, h, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(Role.Patient), InlineData(Role.Doctor), InlineData(Role.Receptionist), InlineData(Role.Pharmacist)]
    public async Task Only_admins_see_reports(Role role) =>
        Assert.Equal(PharmacyOutcome.AccessDenied, (await _service.GetReportAsync(Sample.ActorWith(role), null, null)).Outcome);

    [Fact]
    public async Task Both_end_dates_are_included_in_Dhaka_time()
    {
        await _service.GetReportAsync(Admin, new(2026, 3, 1), new(2026, 3, 2));
        await _repository.Received(1).CountByStatusAsync(Utc(2026, 2, 28, 18), Utc(2026, 3, 2, 18));
        await _repository.Received(1).CountByHourAsync(Utc(2026, 2, 28, 18), Utc(2026, 3, 2, 18), TimeSpan.FromHours(6));
    }

    [Fact]
    public async Task One_day_is_allowed_but_end_before_start_is_not()
    {
        Assert.True((await _service.GetReportAsync(Admin, new(2026, 3, 1), new(2026, 3, 1))).Succeeded);
        Assert.Equal(PharmacyOutcome.Invalid, (await _service.GetReportAsync(Admin, new(2026, 3, 2), new(2026, 3, 1))).Outcome);
    }

    [Fact]
    public async Task Missing_dates_give_30_days()
    {
        var both = (await _service.GetReportAsync(Admin, null, null)).Value!;
        Assert.Equal((new DateOnly(2026, 2, 9), new DateOnly(2026, 3, 10)), (both.From, both.To));
        Assert.Equal(new DateOnly(2026, 1, 30), (await _service.GetReportAsync(Admin, new(2026, 1, 1), null)).Value!.To);
        Assert.Equal(new DateOnly(2026, 1, 1), (await _service.GetReportAsync(Admin, null, new(2026, 1, 30))).Value!.From);
    }

    [Fact]
    public async Task Extreme_dates_are_refused_without_an_error()
    {
        foreach (var date in new[] { DateOnly.MinValue, DateOnly.MaxValue })
        {
            Assert.Equal(PharmacyOutcome.Invalid, (await _service.GetReportAsync(Admin, date, date)).Outcome);
            Assert.Equal(PharmacyOutcome.Invalid, (await _service.GetReportAsync(Admin, date, null)).Outcome);
            Assert.Equal(PharmacyOutcome.Invalid, (await _service.GetReportAsync(Admin, null, date)).Outcome);
        }
    }

    [Fact]
    public async Task No_show_rate_uses_finished_visits_only()
    {
        _repository.CountByStatusAsync(default, default).ReturnsForAnyArgs(new Dictionary<AppointmentStatus, int>
        {
            [AppointmentStatus.Completed] = 6, [AppointmentStatus.NoShow] = 2, [AppointmentStatus.Cancelled] = 5, [AppointmentStatus.Booked] = 7
        });
        var r = (await _service.GetReportAsync(Admin, null, null)).Value!;
        Assert.Equal((20, 5, 8, 2, 0.25m), (r.TotalAppointments, r.CancelledAppointments, r.FinishedVisits, r.NoShows, r.NoShowRate!.Value));
    }

    [Fact]
    public async Task Empty_range_has_no_rate_and_still_exports()
    {
        var r = (await _service.GetReportAsync(Admin, null, null)).Value!;
        Assert.Null(r.NoShowRate);
        Assert.Null(r.PeakHour);
        Assert.Contains("No finished visits", Encoding.UTF8.GetString(AnalyticsExport.ToCsv(r)));
        Assert.Equal("%PDF", Encoding.ASCII.GetString(AnalyticsExport.ToPdf(r), 0, 4));
    }

    [Fact]
    public async Task Busiest_hour_is_the_earliest_of_equals()
    {
        _repository.CountByHourAsync(default, default, default).ReturnsForAnyArgs([new HourCount(9, 1), new HourCount(10, 4), new HourCount(17, 4)]);
        Assert.Equal(10, (await _service.GetReportAsync(Admin, null, null)).Value!.PeakHour);
    }

    [Theory]
    [InlineData("=1+1", "'=1+1"), InlineData("+1", "'+1"), InlineData("-1", "'-1"), InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("\t=1", "'\t=1"), InlineData(" =1", "' =1"), InlineData("=A,\"B\"", "\"'=A,\"\"B\"\"\"")]
    [InlineData("Napa 500 mg", "Napa 500 mg"), InlineData("a,b", "\"a,b\""), InlineData("", ""), InlineData("5-HT", "5-HT")]
    public void Csv_cells_cannot_become_formulas(string value, string expected) =>
        Assert.Equal(expected, AnalyticsExport.CsvCell(value));

    [Fact]
    public async Task Csv_neutralises_names_from_the_database()
    {
        _repository.TopMedicinesAsync(default, default, default).ReturnsForAnyArgs([new MedicineCount("=cmd", "g", 1, 2)]);
        var csv = Encoding.UTF8.GetString(AnalyticsExport.ToCsv((await _service.GetReportAsync(Admin, null, null)).Value!));
        Assert.Contains("\r\n'=cmd,g,1,2\r\n", csv);
    }
}
