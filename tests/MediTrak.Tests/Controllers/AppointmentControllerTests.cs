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

public class AppointmentControllerTests
{
    private const string SlotId = "64b0000000000000000000c1";
    private static readonly RecordActor Receptionist = new("64b000000000000000000031", "Desk", Role.Receptionist);

    private readonly IAppointmentService _service = Substitute.For<IAppointmentService>();
    private readonly FixedClock _clock = new(Sample.Now);
    private readonly IVisitStatusService _visitStatus = Substitute.For<IVisitStatusService>();

    public AppointmentControllerTests()
    {
        _service.GetPatientForBookingAsync(Arg.Any<RecordActor>(), Arg.Any<string?>())
            .Returns(AppointmentResult<User>.Ok(Sample.PatientUser()));
    }

    private readonly IFeedbackService _feedback = Substitute.For<IFeedbackService>();

    private AppointmentController As(RecordActor actor)
    {
        var http = new DefaultHttpContext { User = Sample.Principal(actor) };
        return new AppointmentController(_service, new ClinicTime("Asia/Dhaka"), _clock, _visitStatus, _feedback)
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new TempDataDictionary(http, Substitute.For<ITempDataProvider>()),
            Url = Substitute.For<IUrlHelper>()
        };
    }

    private static T Model<T>(IActionResult result) => Assert.IsType<T>(Assert.IsType<ViewResult>(result).Model);

    private static RedirectToActionResult Redirect(IActionResult result, string action)
    {
        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(action, redirect.ActionName);
        return redirect;
    }

    private static void Problem(int status, AppointmentController c, IActionResult result)
    {
        Assert.Equal("RecordProblem", Assert.IsType<ViewResult>(result).ViewName);
        Assert.Equal(status, c.Response.StatusCode);
        Assert.Equal("Appointment", c.ViewData["BackController"]);
    }

    private static Appointment Booked(DateTime startUtc, bool active = true) => new()
    {
        Id = "64b0000000000000000000d1", SlotId = SlotId, PatientId = Sample.PatientId, PatientName = "Pat One",
        DoctorId = Sample.DoctorId, DoctorName = "Dr. One", HospitalName = "Demo Hospital",
        StartUtc = startUtc, EndUtc = startUtc.AddMinutes(30), ClinicDate = "2026-03-10",
        Status = active ? AppointmentStatus.Booked : AppointmentStatus.Cancelled, IsActive = active, BookedByRole = Role.Patient
    };

    private void BookingReturns(AppointmentResult<Appointment> result) =>
        _service.BookAsync(default!, default!, default).ReturnsForAnyArgs(result);

    private static BookAppointmentFormModel Form(string? patientId = null) =>
        new() { SlotId = SlotId, DoctorId = Sample.DoctorId, PatientId = patientId };

    // ---- access attributes

    [Fact]
    public void Controller_allows_patients_receptionists_and_doctors() =>
        Assert.Equal("Patient,Receptionist,Doctor", typeof(AppointmentController).GetCustomAttribute<AuthorizeAttribute>()!.Roles);

    [Theory]
    [InlineData("Book", "Patient,Receptionist"), InlineData("Slots", "Patient,Receptionist"),
     InlineData("Mine", "Patient,Receptionist"), InlineData("Schedule", "Doctor")]
    public void Actions_are_restricted_to_the_right_roles(string action, string roles)
    {
        var methods = typeof(AppointmentController).GetMethods().Where(m => m.Name == action).ToList();
        Assert.NotEmpty(methods);
        Assert.All(methods, m => Assert.Equal(roles, m.GetCustomAttribute<AuthorizeAttribute>()?.Roles));
    }

    [Fact]
    public void Every_post_checks_the_antiforgery_token()
    {
        var posts = typeof(AppointmentController).GetMethods().Where(m => m.GetCustomAttribute<HttpPostAttribute>() is not null).ToList();
        Assert.NotEmpty(posts);
        Assert.All(posts, m => Assert.NotNull(m.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>()));
    }

    // ---- index

    [Theory]
    [InlineData(Role.Patient, "Mine"), InlineData(Role.Receptionist, "Book"), InlineData(Role.Doctor, "Schedule")]
    public void Index_sends_each_role_to_its_start_page(Role role, string action) =>
        Redirect(As(Sample.ActorWith(role)).Index(), action);

    // ---- choosing a patient and a doctor

    [Fact]
    public async Task Receptionist_without_a_patient_sees_the_patient_search()
    {
        _service.SearchPatientsAsync(Receptionist, "pat").Returns(AppointmentResult<IReadOnlyList<User>>.Ok([Sample.PatientUser()]));

        var result = await As(Receptionist).Book(patientId: null, query: "pat");

        Assert.Equal("ChoosePatient", Assert.IsType<ViewResult>(result).ViewName);
        var model = Model<PatientPickerViewModel>(result);
        Assert.Equal("pat", model.Query);
        Assert.Equal(Sample.PatientId, Assert.Single(model.Results).Id);
    }

    [Fact]
    public async Task Patient_sees_the_doctor_list_without_a_patient_id_in_links()
    {
        _service.GetBookableDoctorsAsync(Arg.Any<RecordActor>())
            .Returns(AppointmentResult<IReadOnlyList<BookableDoctor>>.Ok([new BookableDoctor(Sample.DoctorId, "Dr. One", "Cardiology", 1500m)]));

        var model = Model<DoctorPickerViewModel>(await As(Sample.Patient).Book(null, null));

        Assert.Null(model.PatientId);
        Assert.False(model.ForAnotherPatient);
        Assert.Equal(new DoctorListItem(Sample.DoctorId, "Dr. One", "Cardiology", "৳1,500"), Assert.Single(model.Doctors));
    }

    [Fact]
    public async Task Receptionist_doctor_list_carries_the_patient_id()
    {
        _service.GetBookableDoctorsAsync(Arg.Any<RecordActor>()).Returns(AppointmentResult<IReadOnlyList<BookableDoctor>>.Ok([]));

        var model = Model<DoctorPickerViewModel>(await As(Receptionist).Book(Sample.PatientId, null));

        Assert.Equal(Sample.PatientId, model.PatientId);
        Assert.Equal("Pat One", model.PatientName);
    }

    [Fact]
    public async Task Patient_asking_for_another_patient_gets_403()
    {
        _service.GetPatientForBookingAsync(Sample.Patient, Sample.OtherPatientId)
            .Returns(AppointmentResult<User>.Fail(AppointmentOutcome.AccessDenied, "own only"));
        var c = As(Sample.Patient);
        Problem(403, c, await c.Book(Sample.OtherPatientId, null));
    }

    // ---- slots

    [Fact]
    public async Task Slots_are_grouped_by_Dhaka_day_with_local_times()
    {
        var lateEvening = new DateTime(2026, 3, 10, 17, 30, 0, DateTimeKind.Utc); // 23:30 Dhaka, 10 March
        var afterMidnight = new DateTime(2026, 3, 10, 18, 30, 0, DateTimeKind.Utc); // 00:30 Dhaka, 11 March
        _service.GetSlotsAsync(Arg.Any<RecordActor>(), Sample.DoctorId, null).Returns(AppointmentResult<DoctorSlots>.Ok(new DoctorSlots(
            new BookableDoctor(Sample.DoctorId, "Dr. One", "Cardiology", 1500m),
            [new SlotOption(SlotId, "Demo Hospital", lateEvening, lateEvening.AddMinutes(30)),
             new SlotOption("64b0000000000000000000c2", "Demo Hospital", afterMidnight, afterMidnight.AddMinutes(30), SlotAvailability.Booked)])));

        var model = Model<SlotPickerViewModel>(await As(Sample.Patient).Slots(Sample.DoctorId, null));

        Assert.Equal(["Tuesday, 10 Mar 2026", "Wednesday, 11 Mar 2026"], model.Days.Select(d => d.DayLabel));
        Assert.Equal("11:30 PM – 12:00 AM", model.Days[0].Slots[0].TimeLabel);
        Assert.Equal(1, model.OpenCount);                      // the booked slot is listed but not open
        Assert.True(model.Days[0].Slots[0].CanBook);
        var booked = model.Days[1].Slots[0];
        Assert.False(booked.CanBook);
        Assert.Equal("Booked", booked.StateLabel);
        Assert.Equal("Dr. One", model.DoctorName);
    }

    [Fact]
    public async Task Slots_of_an_unknown_doctor_give_404()
    {
        _service.GetSlotsAsync(Arg.Any<RecordActor>(), "nope", null).Returns(AppointmentResult<DoctorSlots>.Fail(AppointmentOutcome.NotFound, "Doctor not found."));
        var c = As(Sample.Patient);
        Problem(404, c, await c.Slots("nope", null));
    }

    // ---- booking

    [Fact]
    public async Task Successful_booking_goes_to_my_appointments_with_a_message()
    {
        BookingReturns(AppointmentResult<Appointment>.Ok(Booked(Sample.Now.AddHours(2))));
        var c = As(Sample.Patient);

        var redirect = Redirect(await c.Book(Form()), "Mine");

        Assert.Null(redirect.RouteValues!["patientId"]);
        Assert.Contains("Dr. One", (string)c.TempData["StatusMessage"]!);
        Assert.Contains("10 Mar 2026, 6:00 PM", (string)c.TempData["StatusMessage"]!);
        await _service.Received(1).BookAsync(Arg.Is<RecordActor>(a => a.Id == Sample.PatientId), SlotId, null);
    }

    [Fact]
    public async Task Receptionist_booking_returns_to_the_patients_list()
    {
        BookingReturns(AppointmentResult<Appointment>.Ok(Booked(Sample.Now.AddHours(2))));
        var redirect = Redirect(await As(Receptionist).Book(Form(Sample.PatientId)), "Mine");
        Assert.Equal(Sample.PatientId, redirect.RouteValues!["patientId"]);
    }

    [Theory]
    [InlineData(AppointmentOutcome.SlotUnavailable), InlineData(AppointmentOutcome.AlreadyBookedThatDay),
     InlineData(AppointmentOutcome.PatientBlocked), InlineData(AppointmentOutcome.SlotInPast), InlineData(AppointmentOutcome.DatabaseUnavailable)]
    public async Task Expected_failures_return_to_the_slots_with_the_reason(AppointmentOutcome outcome)
    {
        BookingReturns(AppointmentResult<Appointment>.Fail(outcome, "This slot has just been taken."));
        var c = As(Sample.Patient);

        var redirect = Redirect(await c.Book(Form()), "Slots");

        Assert.Equal(Sample.DoctorId, redirect.RouteValues!["id"]);
        Assert.Equal("This slot has just been taken.", c.TempData["BookingError"]);
    }

    [Theory]
    [InlineData(AppointmentOutcome.AccessDenied, 403), InlineData(AppointmentOutcome.NotFound, 404)]
    public async Task Access_problems_show_the_problem_page(AppointmentOutcome outcome, int status)
    {
        BookingReturns(AppointmentResult<Appointment>.Fail(outcome, "no"));
        var c = As(Sample.Patient);
        Problem(status, c, await c.Book(Form(Sample.OtherPatientId)));
    }

    [Fact]
    public async Task Invalid_form_is_not_sent_to_the_service()
    {
        var c = As(Sample.Patient);
        c.ModelState.AddModelError(nameof(BookAppointmentFormModel.SlotId), "Required");

        Redirect(await c.Book(Form()), "Slots");

        Assert.NotNull(c.TempData["BookingError"]);
        await _service.DidNotReceiveWithAnyArgs().BookAsync(default!, default!, default);
    }

    // ---- lists

    [Fact]
    public async Task My_appointments_split_upcoming_from_past_and_cancelled()
    {
        _service.GetPatientAppointmentsAsync(Arg.Any<RecordActor>(), null).Returns(AppointmentResult<IReadOnlyList<Appointment>>.Ok(
        [
            Booked(Sample.Now.AddDays(-2)),                // finished
            Booked(Sample.Now.AddDays(1)),                 // upcoming
            Booked(Sample.Now.AddDays(2), active: false),  // cancelled
            Booked(Sample.Now.AddMinutes(-10))             // started 10 minutes ago, not over yet
        ]));

        var model = Model<AppointmentListViewModel>(await As(Sample.Patient).Mine(null));

        Assert.Equal(2, model.Upcoming.Count);
        Assert.Equal(2, model.Past.Count);
        Assert.Equal("Cancelled", model.Past[0].Status);
        Assert.Equal("status-inactive", model.Past[0].StatusCss);
        Assert.Equal("Online", model.Upcoming[0].BookedBy);
    }

    [Fact]
    public async Task Receptionist_without_a_patient_is_sent_to_choose_one() =>
        Redirect(await As(Receptionist).Mine(null), "Book");

    [Fact]
    public async Task Doctor_schedule_is_grouped_by_day()
    {
        _service.GetDoctorScheduleAsync(Arg.Any<RecordActor>()).Returns(AppointmentResult<IReadOnlyList<Appointment>>.Ok(
            [Booked(Sample.Now.AddHours(2)), Booked(Sample.Now.AddDays(1)), Booked(Sample.Now.AddHours(1))]));

        var model = Model<DoctorScheduleViewModel>(await As(Sample.Doctor).Schedule());

        Assert.Equal(2, model.Days.Count);
        Assert.Equal(["5:00 PM – 5:30 PM", "6:00 PM – 6:30 PM"], model.Days[0].Appointments.Select(a => a.TimeLabel));
        Assert.Equal(3, model.AppointmentCount);
        Assert.Equal("2026-03-10", model.Days[0].Date);                        // posted by "Remove this day"
        Assert.All(model.Days.SelectMany(d => d.Appointments), a => Assert.Equal(Sample.PatientId, a.PatientId)); // record link
    }

    [Fact]
    public async Task Cancelled_appointment_shows_why()
    {
        var cancelled = Booked(Sample.Now.AddDays(1), active: false);
        cancelled.CancellationReason = "Dr. One removed Wednesday, 11 Mar 2026 from their schedule.";
        _service.GetPatientAppointmentsAsync(Arg.Any<RecordActor>(), null).Returns(AppointmentResult<IReadOnlyList<Appointment>>.Ok([cancelled]));

        var item = Assert.Single(Model<AppointmentListViewModel>(await As(Sample.Patient).Mine(null)).Past);

        Assert.Equal("Cancelled", item.Status);
        Assert.Equal(cancelled.CancellationReason, item.Note);
    }

    [Fact]   // F13
    public async Task Only_a_completed_visit_without_a_review_can_be_reviewed()
    {
        Appointment Visit(string id, AppointmentStatus status, int daysAgo)
        {
            var a = Booked(Sample.Now.AddDays(-daysAgo), active: false);
            (a.Id, a.Status) = (id, status);
            return a;
        }
        _service.GetPatientAppointmentsAsync(Arg.Any<RecordActor>(), null).Returns(AppointmentResult<IReadOnlyList<Appointment>>.Ok(
            [Visit("new", AppointmentStatus.Completed, 1), Visit("rated", AppointmentStatus.Completed, 2), Visit("missed", AppointmentStatus.NoShow, 3)]));
        _feedback.GetMyRatingsAsync(Arg.Any<RecordActor>()).Returns(new Dictionary<string, int> { ["rated"] = 4 });

        var past = Model<AppointmentListViewModel>(await As(Sample.Patient).Mine(null)).Past;

        Assert.Equal([(true, null), (false, 4), (false, null)], past.Select(i => (i.CanReview, i.MyRating)));
    }

    [Fact]
    public async Task Schedule_refused_by_the_service_gives_403()
    {
        _service.GetDoctorScheduleAsync(Arg.Any<RecordActor>())
            .Returns(AppointmentResult<IReadOnlyList<Appointment>>.Fail(AppointmentOutcome.AccessDenied, "Only doctors"));
        var c = As(Sample.Patient);
        Problem(403, c, await c.Schedule());
    }
}
