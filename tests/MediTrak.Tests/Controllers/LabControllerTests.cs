using System.Reflection;
using MediTrack.Web.Controllers;
using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using NSubstitute;

namespace MediTrack.Tests.Controllers;

public class LabControllerTests
{
    private readonly ILabService _service = Substitute.For<ILabService>();
    private readonly LabController _controller;

    public LabControllerTests()
    {
        var http = new DefaultHttpContext { User = Sample.Principal(Sample.Doctor) };
        _controller = new LabController(_service, new ClinicTime("Asia/Dhaka"))
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new TempDataDictionary(http, Substitute.For<ITempDataProvider>())
        };
    }

    [Theory]
    [InlineData("Doctor", "Order", "Review", "Reviews")]
    [InlineData("Receptionist", "Worklist", "Collect", "Upload")]
    [InlineData("Patient", "UploadOutside")]
    [InlineData("Doctor,Patient", "Patient", "ForVisit", "Details", "Report")]
    public void Roles_are_declared(string roles, params string[] actions)
    {
        var methods = typeof(LabController).GetMethods().Where(m => actions.Contains(m.Name)).ToList();
        Assert.Equal(actions.Length, methods.Select(m => m.Name).Distinct().Count());
        Assert.All(methods, m => Assert.Equal(roles, m.GetCustomAttribute<AuthorizeAttribute>()?.Roles));
    }

    [Fact]
    public void Every_post_checks_the_antiforgery_token() =>
        Assert.All(typeof(LabController).GetMethods().Where(m => m.GetCustomAttribute<HttpPostAttribute>() is not null),
            m => Assert.NotNull(m.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>()));

    [Theory]
    [InlineData(Role.Patient, "Patient"), InlineData(Role.Doctor, "Reviews"), InlineData(Role.Receptionist, "Worklist")]
    public void Each_role_starts_on_its_own_page(Role role, string action)
    {
        _controller.HttpContext.User = Sample.Principal(Sample.ActorWith(role));
        Assert.Equal(action, Assert.IsType<RedirectToActionResult>(_controller.Index()).ActionName);
    }

    [Fact]
    public async Task A_report_is_a_download_that_is_not_sniffed_or_cached()
    {
        _service.GetFileAsync(default!, default!).ReturnsForAnyArgs(RecordResult<CheckedReport>.Ok(new CheckedReport("cbc.pdf", "application/pdf", [1])));
        var file = Assert.IsType<FileContentResult>(await _controller.Report("x"));
        Assert.Equal(("application/pdf", "cbc.pdf"), (file.ContentType, file.FileDownloadName));
        Assert.Equal("nosniff", _controller.Response.Headers.XContentTypeOptions);
        Assert.Equal("no-store", _controller.Response.Headers.CacheControl);
    }

    [Theory]
    [InlineData(RecordOutcome.AccessDenied, 403), InlineData(RecordOutcome.NotFound, 404)]
    public async Task Another_patients_report_is_refused(RecordOutcome outcome, int status)
    {
        _service.GetFileAsync(default!, default!).ReturnsForAnyArgs(RecordResult<CheckedReport>.Fail(outcome, "no"));
        Assert.Equal("RecordProblem", Assert.IsType<ViewResult>(await _controller.Report("x")).ViewName);
        Assert.Equal(status, _controller.Response.StatusCode);
    }

    [Fact]
    public async Task A_refused_file_shows_the_reason_on_the_upload_page()
    {
        var order = new LabOrder { Id = "x", TestName = "CBC", PatientName = "Pat One" };
        _service.UploadResultAsync(default!, default!, default).ReturnsForAnyArgs(RecordResult<LabOrder>.Fail(RecordOutcome.Invalid, "too big"));
        _service.GetForUploadAsync(default!, default!).ReturnsForAnyArgs(RecordResult<LabOrder>.Ok(order));
        var view = Assert.IsType<ViewResult>(await _controller.Upload("x", null));
        Assert.Equal("Pat One", Assert.IsType<LabUploadViewModel>(view.Model).Order!.PatientName);
        Assert.Equal("too big", _controller.ModelState[string.Empty]!.Errors.Single().ErrorMessage);
    }
}
