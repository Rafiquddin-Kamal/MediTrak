using System.Reflection;
using MediTrack.Web.Controllers;
using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using MediTrack.Web.ViewComponents;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewComponents;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using NSubstitute;

namespace MediTrack.Tests.Controllers;

/// <summary>The doctor's "Remove day" / "Remove schedule" actions and the patient's cancellation notice.</summary>
public class ScheduleChangeControllerTests
{
    private readonly IScheduleChangeService _changes = Substitute.For<IScheduleChangeService>();
    private readonly IDoctorLeaveService _leave = Substitute.For<IDoctorLeaveService>();

    private AvailabilityController Doctor()
    {
        var http = new DefaultHttpContext { User = Sample.Principal(Sample.Doctor) };
        return new AvailabilityController(
            Substitute.For<IAvailabilityManagementService>(), Substitute.For<IAvailabilityService>(),
            Substitute.For<IAvailabilityTemplateRepository>(), Substitute.For<IHospitalRepository>(),
            Substitute.For<IDoctorProfileRepository>(), _changes, _leave, new FixedClock(Sample.Now))
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new TempDataDictionary(http, Substitute.For<ITempDataProvider>())
        };
    }

    [Fact]
    public void Availability_is_for_doctors_and_the_new_posts_check_the_antiforgery_token()
    {
        Assert.Equal("Doctor", typeof(AvailabilityController).GetCustomAttribute<AuthorizeAttribute>()!.Roles);
        foreach (var action in new[] { "RemoveDay", "Remove" })
        {
            var method = typeof(AvailabilityController).GetMethod(action)!;
            Assert.NotNull(method.GetCustomAttribute<HttpPostAttribute>());
            Assert.NotNull(method.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>());
        }
    }

    [Fact]
    public async Task RemoveDay_passes_the_clinic_day_and_shows_the_result()
    {
        _leave.StartDayAsync(default!, default).ReturnsForAnyArgs(new DoctorLeaveResult(true, "Leave recorded."));
        var c = Doctor();

        var redirect = Assert.IsType<RedirectToActionResult>(await c.RemoveDay("2026-03-12", null));

        Assert.Equal("Index", redirect.ActionName);
        Assert.Equal("Leave recorded.", c.TempData["AvailabilityMessage"]);
        await _leave.Received(1).StartDayAsync(Arg.Is<RecordActor>(a => a.Id == Sample.DoctorId && a.Role == Role.Doctor), new DateOnly(2026, 3, 12));
    }

    [Fact]
    public async Task RemoveDay_from_the_schedule_page_returns_there()
    {
        _leave.StartDayAsync(default!, default).ReturnsForAnyArgs(new DoctorLeaveResult(true, "Leave recorded."));
        var c = Doctor();

        var redirect = Assert.IsType<RedirectToActionResult>(await c.RemoveDay("2026-03-12", "Schedule"));

        Assert.Equal(("Schedule", "Appointment"), (redirect.ActionName, redirect.ControllerName));
        Assert.Equal("Leave recorded.", c.TempData["StatusMessage"]);
    }

    [Theory]
    [InlineData("12/03/2026"), InlineData("tomorrow"), InlineData("")]
    public async Task RemoveDay_with_a_bad_date_is_not_sent_to_the_service(string date)
    {
        var c = Doctor();
        Assert.IsType<RedirectToActionResult>(await c.RemoveDay(date, null));
        Assert.NotNull(c.TempData["AvailabilityError"]);
        await _leave.DidNotReceiveWithAnyArgs().StartDayAsync(default!, default);
    }

    [Fact]
    public async Task RemoveDay_does_not_redirect_to_unknown_pages()
    {
        _leave.StartDayAsync(default!, default).ReturnsForAnyArgs(new DoctorLeaveResult(true, "Leave recorded."));
        var redirect = Assert.IsType<RedirectToActionResult>(await Doctor().RemoveDay("2026-03-12", "https://evil.example"));
        Assert.Equal("Index", redirect.ActionName);
        Assert.Null(redirect.ControllerName);
    }

    [Fact]
    public async Task Failed_removal_is_shown_as_an_error()
    {
        _leave.StartDayAsync(default!, default).ReturnsForAnyArgs(new DoctorLeaveResult(false, "past"));
        var c = Doctor();
        await c.RemoveDay("2026-03-01", null);
        Assert.Equal("past", c.TempData["AvailabilityError"]);
    }

    [Fact]
    public async Task Removing_another_doctors_schedule_shows_a_not_found_error()
    {
        _leave.StartWeeklyScheduleAsync(default!, default!).ReturnsForAnyArgs(new DoctorLeaveResult(false, "no"));
        var controller = Doctor();
        Assert.IsType<RedirectToActionResult>(await controller.Remove(Sample.UnknownId));
        Assert.Equal("no", controller.TempData["AvailabilityError"]);
    }

    [Fact]
    public async Task Removing_a_weekly_schedule_returns_to_availability_with_the_message()
    {
        _leave.StartWeeklyScheduleAsync(default!, default!).ReturnsForAnyArgs(new DoctorLeaveResult(true, "Leave recorded."));
        var c = Doctor();
        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(await c.Remove("64b0000000000000000000b1")).ActionName);
        Assert.Equal("Leave recorded.", c.TempData["AvailabilityMessage"]);
    }

    // ------------------------------------------------------------------ the notice a patient sees after logging in

    private static CancellationNoticesViewComponent Notices(INotificationService notifications, RecordActor actor, string path = "/")
    {
        var http = new DefaultHttpContext { User = Sample.Principal(actor) };
        http.Request.Path = path;
        return new CancellationNoticesViewComponent(notifications, new ClinicTime("Asia/Dhaka"))
        {
            ViewComponentContext = new ViewComponentContext { ViewContext = new ViewContext { HttpContext = http } }
        };
    }

    [Fact]
    public async Task Patient_with_unread_cancellations_sees_them_with_a_way_back()
    {
        var notifications = Substitute.For<INotificationService>();
        notifications.GetUnreadAsync(Sample.PatientId, NotificationCategory.Appointment, AppointmentNotices.CancelledTitle).Returns(
            [new Notification { Id = "64b0000000000000000000e9", Message = "Your appointment … has been cancelled.", CreatedAt = Sample.Now }]);

        var result = await Notices(notifications, Sample.Patient, "/Appointment/Mine").InvokeAsync();

        var model = Assert.IsType<CancellationNoticesViewModel>(Assert.IsType<ViewViewComponentResult>(result).ViewData!.Model);
        var notice = Assert.Single(model.Notices);
        Assert.Equal("64b0000000000000000000e9", notice.NotificationId);
        Assert.Equal("10 Mar 2026, 4:00 PM", notice.SentAt);
        Assert.Equal("/Appointment/Mine", model.ReturnUrl);
    }

    [Fact]
    public async Task Nothing_is_shown_without_unread_cancellations()
    {
        var notifications = Substitute.For<INotificationService>();
        notifications.GetUnreadAsync(default!, default, default!).ReturnsForAnyArgs([]);
        Assert.IsType<ContentViewComponentResult>(await Notices(notifications, Sample.Patient).InvokeAsync());
    }

    [Fact]
    public async Task Doctors_are_never_shown_patient_cancellation_notices()
    {
        var notifications = Substitute.For<INotificationService>();
        Assert.IsType<ContentViewComponentResult>(await Notices(notifications, Sample.Doctor).InvokeAsync());
        await notifications.DidNotReceiveWithAnyArgs().GetUnreadAsync(default!, default, default!);
    }
}
