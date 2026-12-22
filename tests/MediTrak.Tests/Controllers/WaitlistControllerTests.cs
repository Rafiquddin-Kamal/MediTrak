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

public class WaitlistControllerTests
{
    private const string EntryId = "64b0000000000000000000f1";
    private readonly IWaitlistService _service = Substitute.For<IWaitlistService>();
    private readonly WaitlistController _controller;

    public WaitlistControllerTests()
    {
        var http = new DefaultHttpContext { User = Sample.Principal(Sample.Patient) };
        _controller = new WaitlistController(_service, new ClinicTime("Asia/Dhaka"))
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new TempDataDictionary(http, Substitute.For<ITempDataProvider>())
        };
    }

    private static WaitlistEntry Entry(WaitlistStatus status) => new()
    {
        Id = EntryId, DoctorId = Sample.DoctorId, DoctorName = "Dr. One", ClinicDate = "2026-03-11", Status = status,
        OfferStartUtc = Sample.Now.AddHours(20), OfferHospitalName = "Demo Hospital", OfferExpiresAt = Sample.Now.AddMinutes(15)
    };

    [Fact]
    public void Only_patients_have_access() =>
        Assert.Equal("Patient", typeof(WaitlistController).GetCustomAttribute<AuthorizeAttribute>()!.Roles);

    [Fact]
    public void Every_post_checks_the_antiforgery_token()
    {
        var posts = typeof(WaitlistController).GetMethods().Where(m => m.GetCustomAttribute<HttpPostAttribute>() is not null).ToList();
        Assert.Equal(3, posts.Count);
        Assert.All(posts, m => Assert.NotNull(m.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>()));
    }

    [Fact]
    public async Task Index_separates_offers_waiting_and_past_and_shows_a_lapsed_offer_as_expired()
    {
        _service.GetMineAsync(Sample.Patient).Returns(AppointmentResult<IReadOnlyList<WaitlistItem>>.Ok(
        [
            new WaitlistItem(Entry(WaitlistStatus.Offered), null, true),
            new WaitlistItem(Entry(WaitlistStatus.Offered), null, false),
            new WaitlistItem(Entry(WaitlistStatus.Waiting), 2, false)
        ]));

        var model = Assert.IsType<WaitlistViewModel>(Assert.IsType<ViewResult>(await _controller.Index()).Model);

        Assert.Equal("4:15 PM", Assert.Single(model.Offers).HeldUntil);
        Assert.Equal(2, Assert.Single(model.Waiting).Position);
        Assert.Equal("Expired", Assert.Single(model.Past).Status);
    }

    [Fact]
    public async Task Join_redirects_to_the_waitlist_or_back_to_the_slots_with_the_reason()
    {
        _service.JoinAsync(Sample.Patient, Sample.DoctorId, "2026-03-11").Returns(
            AppointmentResult<WaitlistEntry>.Ok(Entry(WaitlistStatus.Waiting)),
            AppointmentResult<WaitlistEntry>.Fail(AppointmentOutcome.AlreadyOnWaitlist, "Already."));

        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(await _controller.Join(Sample.DoctorId, "2026-03-11")).ActionName);
        var back = Assert.IsType<RedirectToActionResult>(await _controller.Join(Sample.DoctorId, "2026-03-11"));
        Assert.Equal(("Slots", "Appointment"), (back.ActionName, back.ControllerName));
        Assert.Equal("Already.", _controller.TempData["BookingError"]);
    }

    [Fact]
    public async Task Accept_goes_to_my_appointments_or_back_with_the_reason()
    {
        _service.AcceptAsync(Sample.Patient, EntryId).Returns(
            AppointmentResult<Appointment>.Ok(new Appointment { DoctorName = "Dr. One", StartUtc = Sample.Now }),
            AppointmentResult<Appointment>.Fail(AppointmentOutcome.OfferExpired, "Expired."));

        Assert.Equal("Mine", Assert.IsType<RedirectToActionResult>(await _controller.Accept(EntryId)).ActionName);
        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(await _controller.Accept(EntryId)).ActionName);
        Assert.Equal("Expired.", _controller.TempData["BookingError"]);
    }

    [Theory]
    [InlineData(AppointmentOutcome.AccessDenied, 403), InlineData(AppointmentOutcome.NotFound, 404)]
    public async Task Another_patients_or_unknown_entries_show_a_problem_page(AppointmentOutcome outcome, int status)
    {
        _service.AcceptAsync(default!, default!).ReturnsForAnyArgs(AppointmentResult<Appointment>.Fail(outcome, "No."));
        _service.LeaveAsync(default!, default!).ReturnsForAnyArgs(AppointmentResult<WaitlistEntry>.Fail(outcome, "No."));
        foreach (var result in new[] { await _controller.Accept(EntryId), await _controller.Leave(EntryId) })
        {
            Assert.Equal("RecordProblem", Assert.IsType<ViewResult>(result).ViewName);
            Assert.Equal(status, _controller.Response.StatusCode);
        }
    }
}
