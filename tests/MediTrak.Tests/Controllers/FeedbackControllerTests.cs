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

public class FeedbackControllerTests
{
    private readonly IFeedbackService _service = Substitute.For<IFeedbackService>();
    private readonly FeedbackController _controller;

    public FeedbackControllerTests()
    {
        var http = new DefaultHttpContext { User = Sample.Principal(Sample.Patient) };
        _controller = new FeedbackController(_service, new ClinicTime("Asia/Dhaka"))
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new TempDataDictionary(http, Substitute.For<ITempDataProvider>())
        };
    }

    [Fact]
    public void Roles_and_antiforgery_are_declared()
    {
        Assert.Equal("Patient,Doctor,Admin", typeof(FeedbackController).GetCustomAttribute<AuthorizeAttribute>()!.Roles);
        var methods = typeof(FeedbackController).GetMethods();
        Assert.All(methods.Where(m => m.Name == "Create"), m => Assert.Equal("Patient", m.GetCustomAttribute<AuthorizeAttribute>()?.Roles));
        Assert.All(methods.Where(m => m.Name is "Moderate" or "Hide" or "Restore"), m => Assert.Equal("Admin", m.GetCustomAttribute<AuthorizeAttribute>()?.Roles));
        Assert.All(methods.Where(m => m.GetCustomAttribute<HttpPostAttribute>() is not null), m => Assert.NotNull(m.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>()));
    }

    [Fact]
    public async Task An_invalid_review_returns_to_the_form_with_the_text()
    {
        _service.SubmitAsync(default!, default, default, default).ReturnsForAnyArgs(RecordResult<Feedback>.Fail(RecordOutcome.Invalid, "stars"));
        _service.GetForReviewAsync(default!, default).ReturnsForAnyArgs(RecordResult<Appointment>.Ok(new Appointment { DoctorName = "Dr. One", StartUtc = Sample.Now }));
        var view = Assert.IsType<ViewResult>(await _controller.Create(new FeedbackFormViewModel { AppointmentId = "x", Comment = "Long text" }));
        var model = Assert.IsType<FeedbackFormViewModel>(view.Model);
        Assert.Equal(("Long text", "Dr. One"), (model.Comment, model.DoctorName));
        Assert.Equal("stars", _controller.ModelState[string.Empty]!.Errors.Single().ErrorMessage);
    }

    [Theory]
    [InlineData(RecordOutcome.AccessDenied, 403), InlineData(RecordOutcome.NotFound, 404), InlineData(RecordOutcome.Locked, 400), InlineData(RecordOutcome.Duplicate, 400)]
    public async Task A_refused_review_shows_why(RecordOutcome outcome, int status)
    {
        _service.SubmitAsync(default!, default, default, default).ReturnsForAnyArgs(RecordResult<Feedback>.Fail(outcome, "no"));
        Assert.Equal("RecordProblem", Assert.IsType<ViewResult>(await _controller.Create(new FeedbackFormViewModel())).ViewName);
        Assert.Equal(status, _controller.Response.StatusCode);
    }

    [Theory]
    [InlineData(0, 0, "No ratings yet"), InlineData(5, 1, "★ 5.0 from 1 review"), InlineData(4.25, 4, "from 4 reviews")]
    public async Task The_summary_shows_the_average(double average, int count, string expected)
    {
        _service.GetForDoctorAsync(default, default).ReturnsForAnyArgs(RecordResult<DoctorReviews>.Ok(new DoctorReviews(Sample.DoctorId, "Dr. One", average, count, [], 1, false)));
        Assert.Contains(expected, Assert.IsType<DoctorReviewsViewModel>(Assert.IsType<ViewResult>(await _controller.Doctor(Sample.DoctorId)).Model).Summary);
    }
}
