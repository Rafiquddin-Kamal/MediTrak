using MediTrack.Web.Infrastructure;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediTrack.Web.Controllers;

/// <summary>F20 – the admin's report page and its CSV and PDF downloads.</summary>
[Authorize(Roles = "Admin")]
public sealed class AnalyticsController : Controller
{
    private readonly IAnalyticsService _analytics;

    public AnalyticsController(IAnalyticsService analytics) => _analytics = analytics;

    // GET /Analytics?from=2026-01-01&to=2026-01-31
    [HttpGet]
    public async Task<IActionResult> Index(DateOnly? from, DateOnly? to)
    {
        var result = await LoadAsync(from, to);
        if (result.Succeeded) return View(result.Value);
        if (result.Outcome != PharmacyOutcome.Invalid) return this.PharmacyProblem(result);

        // A wrong range: keep the form, show why, and no figures.
        ModelState.AddModelError(string.Empty, result.Message!);
        (ViewData["From"], ViewData["To"]) = (from, to);
        return View(model: null);
    }

    [HttpGet]
    public Task<IActionResult> Csv(DateOnly? from, DateOnly? to) => DownloadAsync(from, to, AnalyticsExport.ToCsv, "text/csv", "csv");

    [HttpGet]
    public Task<IActionResult> Pdf(DateOnly? from, DateOnly? to) => DownloadAsync(from, to, AnalyticsExport.ToPdf, "application/pdf", "pdf");

    private async Task<IActionResult> DownloadAsync(DateOnly? from, DateOnly? to, Func<AnalyticsReport, byte[]> create, string contentType, string extension)
    {
        var result = await LoadAsync(from, to);
        return result.Succeeded
            ? File(create(result.Value!), contentType, $"meditrak-report-{result.Value!.From:yyyyMMdd}-{result.Value.To:yyyyMMdd}.{extension}")
            : this.PharmacyProblem(result);
    }

    private async Task<PharmacyResult<AnalyticsReport>> LoadAsync(DateOnly? from, DateOnly? to) => ModelState.IsValid
        ? await _analytics.GetReportAsync(User.ToRecordActor(), from, to)
        : PharmacyResult<AnalyticsReport>.Fail(PharmacyOutcome.Invalid, "Enter valid dates.");
}
