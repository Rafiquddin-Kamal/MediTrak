using System.Reflection;
using MediTrack.Web.Controllers;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;

namespace MediTrack.Tests.Controllers;

public class AnalyticsControllerTests
{
    private readonly IAnalyticsService _analytics = Substitute.For<IAnalyticsService>();

    private AnalyticsController Controller => new(_analytics)
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = Sample.Principal(Sample.ActorWith(MediTrack.Web.Models.Role.Admin)) } }
    };

    [Fact]
    public void Only_admins_may_open_it() => Assert.Equal("Admin", typeof(AnalyticsController).GetCustomAttribute<AuthorizeAttribute>()!.Roles);

    [Fact]
    public async Task Wrong_range_shows_the_reason_and_no_figures()
    {
        _analytics.GetReportAsync(default!, default, default).ReturnsForAnyArgs(PharmacyResult<AnalyticsReport>.Fail(PharmacyOutcome.Invalid, "wrong"));
        var controller = Controller;
        Assert.Null(Assert.IsType<ViewResult>(await controller.Index(new(2026, 2, 1), new(2026, 1, 1))).Model);
        Assert.Equal("wrong", controller.ModelState[string.Empty]!.Errors[0].ErrorMessage);
    }

    [Fact]
    public async Task Csv_download_names_the_range()
    {
        _analytics.GetReportAsync(default!, default, default).ReturnsForAnyArgs(PharmacyResult<AnalyticsReport>.Ok(
            new AnalyticsReport(new(2026, 1, 1), new(2026, 1, 31), 0, 0, 0, 0, null, [], [], null, [])));
        var file = Assert.IsType<FileContentResult>(await Controller.Csv(null, null));
        Assert.Equal(("text/csv", "meditrak-report-20260101-20260131.csv"), (file.ContentType, file.FileDownloadName));
    }
}
