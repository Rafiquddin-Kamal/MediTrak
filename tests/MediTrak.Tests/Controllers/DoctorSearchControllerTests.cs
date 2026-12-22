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

/// <summary>F4 – the controller with a substitute IDoctorSearchService: roles, antiforgery, mapping and redirects.</summary>
public class DoctorSearchControllerTests
{
    private const string SlotId = "64b0000000000000000000c1";
    private const string HospitalId = "64b000000000000000000021";
    private static readonly RecordActor Doctor = new(Sample.DoctorId, "Dr. One", Role.Doctor);

    private readonly IDoctorSearchService _service = Substitute.For<IDoctorSearchService>();

    public DoctorSearchControllerTests()
    {
        _service.FirstSearchDay.Returns(new DateOnly(2026, 3, 10));
        _service.LastSearchDay.Returns(new DateOnly(2026, 3, 24));
        _service.GetFilterOptionsAsync(Arg.Any<RecordActor>()).Returns(AppointmentResult<DoctorSearchFilterOptions>.Ok(
            new DoctorSearchFilterOptions(["Cardiology"], [new HospitalOption(HospitalId, "Alpha Hospital")])));
        _service.SearchAsync(Arg.Any<RecordActor>(), Arg.Any<DoctorSearchCriteria>())
            .Returns(AppointmentResult<IReadOnlyList<DoctorSearchResult>>.Ok([]));
    }

    private DoctorSearchController As(RecordActor actor)
    {
        var http = new DefaultHttpContext { User = Sample.Principal(actor) };
        return new DoctorSearchController(_service, new ClinicTime("Asia/Dhaka"))
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new TempDataDictionary(http, Substitute.For<ITempDataProvider>()),
            Url = Substitute.For<IUrlHelper>()
        };
    }

    private static DoctorSearchViewModel Model(IActionResult result) =>
        Assert.IsType<DoctorSearchViewModel>(Assert.IsType<ViewResult>(result).Model);

    private static void Problem(int status, DoctorSearchController c, IActionResult result)
    {
        Assert.Equal("RecordProblem", Assert.IsType<ViewResult>(result).ViewName);
        Assert.Equal(status, c.Response.StatusCode);
        Assert.Equal("DoctorSearch", c.ViewData["BackController"]);
    }

    private static DoctorSearchResult Result(string id, string name, double rating = 0, int count = 0) => new(
        id, name, "Cardiology", 1500m, rating, count,
        // 10 Mar 2026 11:00 UTC = 17:00 Dhaka
        new EarliestSlot(SlotId, HospitalId, "Alpha Hospital", new DateTime(2026, 3, 10, 11, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 3, 10, 11, 30, 0, DateTimeKind.Utc)));

    private static BookEarliestFormModel Form() => new()
    {
        SlotId = SlotId, DoctorId = Sample.DoctorId, Specialty = "Cardiology", HospitalId = HospitalId, MaxFee = 2000m,
        Date = new DateOnly(2026, 3, 10)
    };

    // ---- access attributes

    [Fact]
    public void Controller_is_for_patients_only() =>
        Assert.Equal("Patient", typeof(DoctorSearchController).GetCustomAttribute<AuthorizeAttribute>()!.Roles);

    [Fact]
    public void No_action_widens_the_roles()
    {
        var actions = typeof(DoctorSearchController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        Assert.All(actions, m => Assert.Null(m.GetCustomAttribute<AuthorizeAttribute>()));
        Assert.All(actions, m => Assert.Null(m.GetCustomAttribute<AllowAnonymousAttribute>()));
    }

    [Fact]
    public void Every_post_checks_the_antiforgery_token()
    {
        var posts = typeof(DoctorSearchController).GetMethods().Where(m => m.GetCustomAttribute<HttpPostAttribute>() is not null).ToList();
        Assert.NotEmpty(posts);
        Assert.All(posts, m => Assert.NotNull(m.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>()));
    }

    [Fact]
    public async Task Wrong_role_reaching_the_action_gets_403()
    {
        _service.GetFilterOptionsAsync(Doctor).Returns(
            AppointmentResult<DoctorSearchFilterOptions>.Fail(AppointmentOutcome.AccessDenied, "Only patients can search for doctors."));
        var c = As(Doctor);
        Problem(StatusCodes.Status403Forbidden, c, await c.Index(new DoctorSearchFormModel()));
        await _service.DidNotReceiveWithAnyArgs().SearchAsync(default!, default!);
    }

    [Fact]
    public async Task Wrong_role_cannot_book_earliest()
    {
        _service.BookEarliestAsync(Doctor, SlotId).Returns(
            AppointmentResult<Appointment>.Fail(AppointmentOutcome.AccessDenied, "Only patients can search for doctors."));
        var c = As(Doctor);
        Problem(StatusCodes.Status403Forbidden, c, await c.BookEarliest(Form()));
    }

    // ---- Index

    [Fact]
    public async Task Index_passes_the_filters_to_the_service_and_shows_ranked_cards_in_clinic_time()
    {
        _service.SearchAsync(Arg.Any<RecordActor>(), Arg.Any<DoctorSearchCriteria>())
            .Returns(AppointmentResult<IReadOnlyList<DoctorSearchResult>>.Ok([
                Result(Sample.DoctorId, "Dr. One", 4.25, 1), Result(Sample.OtherDoctorId, "Dr. Two")
            ]));
        var filters = new DoctorSearchFormModel { Specialty = "cardiology", HospitalId = HospitalId, MaxFee = 2000m, Date = new DateOnly(2026, 3, 10) };

        var model = Model(await As(Sample.Patient).Index(filters));

        await _service.Received(1).SearchAsync(Sample.Patient,
            new DoctorSearchCriteria { Specialty = "cardiology", HospitalId = HospitalId, MaxFee = 2000m, Date = new DateOnly(2026, 3, 10) });
        Assert.Equal(["Cardiology"], model.Specialties);
        Assert.Equal(("2026-03-10", "2026-03-24"), (model.MinDate, model.MaxDate));
        Assert.Null(model.ErrorMessage);
        var first = model.Results[0];
        Assert.Equal(new DoctorSearchCard(1, Sample.DoctorId, "Dr. One", "Cardiology", "৳1,500", "★ 4.3 (1 review)", true,
            SlotId, "Tue, 10 Mar 2026", "5:00 PM – 5:30 PM", "Alpha Hospital"), first);
        Assert.Equal((2, "No ratings yet", false), (model.Results[1].Rank, model.Results[1].RatingLabel, model.Results[1].IsRated));
    }

    [Fact]
    public async Task Index_shows_the_service_message_for_an_invalid_filter()
    {
        _service.SearchAsync(Arg.Any<RecordActor>(), Arg.Any<DoctorSearchCriteria>())
            .Returns(AppointmentResult<IReadOnlyList<DoctorSearchResult>>.Fail(AppointmentOutcome.Invalid, "The date cannot be in the past."));
        var model = Model(await As(Sample.Patient).Index(new DoctorSearchFormModel { Date = new DateOnly(2026, 3, 9) }));
        Assert.Equal("The date cannot be in the past.", model.ErrorMessage);
        Assert.Empty(model.Results);
        Assert.Equal(["Cardiology"], model.Specialties); // the form can still be corrected
    }

    [Fact]
    public async Task Index_with_malformed_input_does_not_search()
    {
        var c = As(Sample.Patient);
        c.ModelState.AddModelError("MaxFee", "Enter a maximum fee of 0 or more.");
        var model = Model(await c.Index(new DoctorSearchFormModel()));
        Assert.Equal("Enter a maximum fee of 0 or more.", model.ErrorMessage);
        await _service.DidNotReceiveWithAnyArgs().SearchAsync(default!, default!);
    }

    // ---- BookEarliest

    [Fact]
    public async Task BookEarliest_success_goes_to_my_appointments_with_a_message()
    {
        _service.BookEarliestAsync(Sample.Patient, SlotId).Returns(AppointmentResult<Appointment>.Ok(new Appointment
        {
            Id = "64b0000000000000000000d1", DoctorName = "Dr. One", HospitalName = "Alpha Hospital",
            StartUtc = new DateTime(2026, 3, 10, 11, 0, 0, DateTimeKind.Utc)
        }));
        var c = As(Sample.Patient);

        var redirect = Assert.IsType<RedirectToActionResult>(await c.BookEarliest(Form()));

        Assert.Equal(("Mine", "Appointment"), (redirect.ActionName, redirect.ControllerName));
        Assert.Contains("Dr. One", c.TempData["StatusMessage"] as string);
        Assert.Contains("10 Mar 2026, 5:00 PM", c.TempData["StatusMessage"] as string);
    }

    [Fact]
    public async Task BookEarliest_slot_gone_returns_to_the_same_search_with_the_message()
    {
        _service.BookEarliestAsync(Sample.Patient, SlotId).Returns(
            AppointmentResult<Appointment>.Fail(AppointmentOutcome.SlotUnavailable, DoctorSearchService.SlotGoneMessage));
        var c = As(Sample.Patient);

        var redirect = Assert.IsType<RedirectToActionResult>(await c.BookEarliest(Form()));

        Assert.Equal("Index", redirect.ActionName);
        Assert.Null(redirect.ControllerName);
        Assert.Equal("Cardiology", redirect.RouteValues!["Specialty"]);
        Assert.Equal(HospitalId, redirect.RouteValues["HospitalId"]);
        Assert.Equal(2000m, redirect.RouteValues["MaxFee"]);
        Assert.Equal("2026-03-10", redirect.RouteValues["Date"]);
        Assert.Equal(DoctorSearchService.SlotGoneMessage, c.TempData["SearchError"]);
    }

    [Fact]
    public async Task BookEarliest_other_refusal_is_shown_on_the_search_page()
    {
        _service.BookEarliestAsync(Sample.Patient, SlotId).Returns(
            AppointmentResult<Appointment>.Fail(AppointmentOutcome.PatientBlocked, "Booking is blocked until …"));
        var c = As(Sample.Patient);
        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(await c.BookEarliest(Form())).ActionName);
        Assert.Equal("Booking is blocked until …", c.TempData["SearchError"]);
    }

    [Fact]
    public async Task BookEarliest_without_a_slot_does_not_book()
    {
        var c = As(Sample.Patient);
        c.ModelState.AddModelError("SlotId", "Required");
        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(await c.BookEarliest(new BookEarliestFormModel())).ActionName);
        await _service.DidNotReceiveWithAnyArgs().BookEarliestAsync(default!, default!);
    }
}
