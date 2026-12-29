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

public class RecordAccessControllerTests
{
    private readonly IRecordAccessService _service = Substitute.For<IRecordAccessService>();

    private RecordAccessController As(RecordActor actor)
    {
        var http = new DefaultHttpContext { User = Sample.Principal(actor) };
        return new RecordAccessController(_service, new ClinicTime("Asia/Dhaka"))
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new TempDataDictionary(http, Substitute.For<ITempDataProvider>())
        };
    }

    [Theory]
    [InlineData("Index", "Patient"), InlineData("Grant", "Patient"), InlineData("Revoke", "Patient"), InlineData("Emergency", "Doctor")]
    public void Actions_are_limited_to_one_role_and_posts_check_the_antiforgery_token(string action, string role)
    {
        var methods = typeof(RecordAccessController).GetMethods().Where(m => m.Name == action).ToList();
        Assert.NotEmpty(methods);
        Assert.All(methods, m => Assert.Equal(role, m.GetCustomAttribute<AuthorizeAttribute>()?.Roles));
        Assert.All(methods.Where(m => m.IsDefined(typeof(HttpPostAttribute))), m => Assert.True(m.IsDefined(typeof(ValidateAntiForgeryTokenAttribute))));
    }

    [Fact]
    public async Task Index_shows_the_log_without_naming_another_patient()
    {
        AccessLog Entry(Role role, string name, string? reason = null) => new() { ActorRole = role, ActorName = name, Reason = reason, At = Sample.Now };
        _service.GetOverviewAsync(Sample.Patient, 1).Returns(RecordResult<AccessOverview>.Ok(new AccessOverview(
            [new DoctorAccess(Sample.DoctorId, "Dr. One", AccessBasis.None, Sample.Now)], [],
            [Entry(Role.Doctor, "Dr. One", "Collapsed at work"), Entry(Role.Patient, "Secret Name")], 1, false)));

        var model = Assert.IsType<RecordAccessViewModel>(Assert.IsType<ViewResult>(await As(Sample.Patient).Index()).Model);

        Assert.False(Assert.Single(model.Doctors).HasAccess);
        Assert.Equal(["Dr. One", "Another patient"], model.Log.Select(l => l.Who));
        Assert.Equal(("Collapsed at work", "10 Mar 2026, 4:00 PM"), (model.Log[0].Detail, model.Log[0].At));
    }

    [Fact]
    public async Task Grant_and_revoke_pass_the_right_decision()
    {
        _service.DecideAsync(default!, default!, default).ReturnsForAnyArgs(RecordResult<string>.Ok("Dr. One"));
        Assert.IsType<RedirectToActionResult>(await As(Sample.Patient).Grant(Sample.DoctorId));
        await _service.Received(1).DecideAsync(Sample.Patient, Sample.DoctorId, ConsentStatus.Granted);
        Assert.IsType<RedirectToActionResult>(await As(Sample.Patient).Revoke(Sample.DoctorId));
        await _service.Received(1).DecideAsync(Sample.Patient, Sample.DoctorId, ConsentStatus.Revoked);
    }

    [Fact]
    public async Task Emergency_opens_the_record_or_shows_the_form_again()
    {
        var model = new EmergencyAccessViewModel { PatientId = Sample.PatientId, Reason = "Unconscious on arrival" };
        _service.GetEmergencyPatientAsync(Sample.Doctor, Sample.PatientId).Returns(RecordResult<string>.Ok("Pat One"));
        _service.RequestEmergencyAsync(Sample.Doctor, Sample.PatientId, model.Reason).Returns(RecordResult<string>.Ok("Pat One"));
        var redirect = Assert.IsType<RedirectToActionResult>(await As(Sample.Doctor).Emergency(model));
        Assert.Equal(("HealthRecord", "Record", Sample.PatientId), (redirect.ControllerName, redirect.ActionName, redirect.RouteValues!["id"]));

        _service.RequestEmergencyAsync(default!, default!, default).ReturnsForAnyArgs(RecordResult<string>.Fail(RecordOutcome.Invalid, "too short"));
        var c = As(Sample.Doctor);
        Assert.Equal("Emergency", Assert.IsType<ViewResult>(await c.Emergency(model)).ViewName);
        Assert.False(c.ModelState.IsValid);
        Assert.Equal("Pat One", model.PatientName);
    }

    [Theory]
    [InlineData(RecordOutcome.AccessDenied, 403), InlineData(RecordOutcome.NotFound, 404)]
    public async Task Emergency_problem_sets_the_status(RecordOutcome outcome, int status)
    {
        _service.GetEmergencyPatientAsync(default!, default!).ReturnsForAnyArgs(RecordResult<string>.Fail(outcome, "no"));
        var c = As(Sample.Doctor);
        Assert.Equal("RecordProblem", Assert.IsType<ViewResult>(await c.Emergency("x")).ViewName);
        Assert.Equal(status, c.Response.StatusCode);
    }
}
