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

public class HealthRecordControllerTests
{
    private readonly IHealthRecordService _service = Substitute.For<IHealthRecordService>();
    private readonly FixedClock _clock = new(Sample.Now);

    public HealthRecordControllerTests()
    {
        _service.GetPatientAsync(Arg.Any<RecordActor>(), Sample.PatientId).Returns(RecordResult<User>.Ok(Sample.PatientUser()));
    }

    private HealthRecordController As(RecordActor actor)
    {
        var http = new DefaultHttpContext { User = Sample.Principal(actor) };
        return new HealthRecordController(_service, new ClinicTime("Asia/Dhaka"), _clock)
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new TempDataDictionary(http, Substitute.For<ITempDataProvider>()),
            Url = Substitute.For<IUrlHelper>()
        };
    }

    private HealthRecordController Doctor => As(Sample.Doctor);

    private static T Model<T>(IActionResult result) => Assert.IsType<T>(Assert.IsType<ViewResult>(result).Model);

    private static RedirectToActionResult Redirect(IActionResult result, string action, string? id = null)
    {
        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(action, redirect.ActionName);
        if (id is not null) Assert.Equal(id, redirect.RouteValues!["id"]);
        return redirect;
    }

    private static void Problem(int status, HealthRecordController c, IActionResult result)
    {
        Assert.Equal("RecordProblem", Assert.IsType<ViewResult>(result).ViewName);
        Assert.Equal(status, c.Response.StatusCode);
    }

    private static RecordResult<T> Fail<T>(RecordOutcome outcome) => RecordResult<T>.Fail(outcome, "problem");
    private static EncounterFormViewModel VisitForm() => new()
    {
        PatientId = Sample.PatientId, VisitDate = new DateTime(2026, 3, 10, 15, 0, 0), ChiefComplaint = "Cough", Notes = "Dry",
        DiagnosisCode = "J06.9", DiagnosisDescription = "URTI", PulseBpm = 70
    };
    private static HistoryItemFormViewModel HistoryForm() => new()
    {
        PatientId = Sample.PatientId, Type = HistoryItemType.Allergy, Description = "Penicillin",
        Severity = AllergySeverity.Severe, OnsetDate = new DateTime(2020, 5, 1)
    };
    private void EncounterIs(RecordResult<Encounter> r) => _service.GetEncounterAsync(default!, default!).ReturnsForAnyArgs(r);
    private void ItemIs(RecordResult<MedicalHistoryItem> r) => _service.GetHistoryItemAsync(default!, default!).ReturnsForAnyArgs(r);

    // ---- access attributes

    [Fact]
    public void Controller_allows_only_doctors_and_patients() =>
        Assert.Equal("Doctor,Patient", typeof(HealthRecordController).GetCustomAttribute<AuthorizeAttribute>()!.Roles);

    [Theory]
    [InlineData("Patients"), InlineData("NewVisit"), InlineData("EditVisit"), InlineData("AddHistory"), InlineData("EditHistory"), InlineData("ResolveHistory")]
    public void Doctor_only_actions_are_restricted_and_posts_check_the_antiforgery_token(string action)
    {
        var methods = typeof(HealthRecordController).GetMethods().Where(m => m.Name == action).ToList();
        Assert.NotEmpty(methods);
        Assert.All(methods, m => Assert.Equal("Doctor", m.GetCustomAttribute<AuthorizeAttribute>()?.Roles));
        Assert.All(methods.Where(m => m.IsDefined(typeof(HttpPostAttribute))), m => Assert.True(m.IsDefined(typeof(ValidateAntiForgeryTokenAttribute))));
    }

    // ---- Index, Patients, Record

    [Fact]
    public void Index_sends_patient_to_own_record() => Redirect(As(Sample.Patient).Index(), "Record", Sample.PatientId);

    [Fact]
    public void Index_sends_doctor_to_search() => Redirect(Doctor.Index(), "Patients");

    [Fact]
    public async Task Patients_lists_results()
    {
        _service.SearchPatientsAsync(Sample.Doctor, "pat").Returns(RecordResult<IReadOnlyList<User>>.Ok([Sample.PatientUser()]));
        var model = Model<PatientSearchViewModel>(await Doctor.Patients("pat"));
        Assert.Equal("pat", model.Query);
        Assert.Equal(Sample.PatientId, Assert.Single(model.Results).Id);
    }

    [Fact]
    public async Task Patients_denied_is_403()
    {
        _service.SearchPatientsAsync(default!, default).ReturnsForAnyArgs(Fail<IReadOnlyList<User>>(RecordOutcome.AccessDenied));
        var c = Doctor;
        Problem(403, c, await c.Patients(null));
    }

    private void RecordExists()
    {
        MedicalHistoryItem[] history = [Sample.Item(), Sample.Item(HistoryItemType.ChronicCondition, "Asthma"), Sample.Item(HistoryItemType.Surgery, "Appendectomy")];
        _service.GetRecordAsync(default!, default!).ReturnsForAnyArgs(RecordResult<PatientRecord>.Ok(new PatientRecord(
            Sample.PatientUser(), [Sample.Encounter()], history, [history[0]],
            [new TimelineEntry(Sample.Now, TimelineKind.Visit, "Visit", null, "Dr. One", Sample.EncounterId, false)])));
    }

    [Fact]
    public async Task Record_for_the_doctor_is_editable()
    {
        RecordExists();
        var model = Model<PatientRecordViewModel>(await Doctor.Record(Sample.PatientId));
        Assert.True(model.CanWrite);
        Assert.False(model.IsOwnRecord);
        Assert.True(Assert.Single(model.Encounters).CanEdit);
        Assert.True(Assert.Single(model.Allergies).CanResolve);
        Assert.Equal("Asthma", Assert.Single(model.ChronicConditions).Description);
        Assert.Equal("Appendectomy", Assert.Single(model.Surgeries).Description);
        Assert.Equal("Severe", Assert.Single(model.ActiveAllergies).Severity);
        Assert.Equal("Visit", Assert.Single(model.Timeline).Kind);
    }

    [Fact]
    public async Task Record_for_the_patient_is_read_only()
    {
        RecordExists();
        var model = Model<PatientRecordViewModel>(await As(Sample.Patient).Record(Sample.PatientId));
        Assert.False(model.CanWrite);
        Assert.True(model.IsOwnRecord);
        Assert.False(model.Encounters[0].CanEdit);
        Assert.False(model.Allergies[0].CanEdit || model.Allergies[0].CanResolve);
    }

    [Theory]
    [InlineData(RecordOutcome.NotFound, 404), InlineData(RecordOutcome.AccessDenied, 403), InlineData(RecordOutcome.Invalid, 400)]
    public async Task Record_problem_sets_the_http_status(RecordOutcome outcome, int status)
    {
        _service.GetRecordAsync(default!, default!).ReturnsForAnyArgs(Fail<PatientRecord>(outcome));
        var c = Doctor;
        Problem(status, c, await c.Record("x"));
    }

    // ---- Visit, NewVisit, EditVisit

    [Fact]
    public async Task Visit_by_author_can_be_edited()
    {
        EncounterIs(RecordResult<Encounter>.Ok(Sample.Encounter()));
        var model = Model<EncounterDetailsViewModel>(await Doctor.Visit(Sample.EncounterId));
        Assert.True(model.CanEdit);
        Assert.Null(model.EditBlockedReason);
        Assert.Equal("Pat One", model.PatientName);
    }

    [Fact]
    public async Task Visit_explains_why_editing_is_blocked()
    {
        EncounterIs(RecordResult<Encounter>.Ok(Sample.Encounter()));
        Assert.Contains("Only Dr. One", Model<EncounterDetailsViewModel>(await As(Sample.OtherDoctor).Visit(Sample.EncounterId)).EditBlockedReason);
        _clock.Now = Sample.Now.AddDays(2);
        var locked = Model<EncounterDetailsViewModel>(await Doctor.Visit(Sample.EncounterId));
        Assert.StartsWith("Locked since", locked.EditBlockedReason);
        Assert.False(locked.CanEdit);
    }

    [Fact]
    public async Task Visit_not_found_is_404()
    {
        EncounterIs(Fail<Encounter>(RecordOutcome.NotFound));
        var c = Doctor;
        Problem(404, c, await c.Visit("x"));
    }

    [Fact]
    public async Task NewVisit_get_prefills_the_patient()
    {
        var model = Model<EncounterFormViewModel>(await Doctor.NewVisit(Sample.PatientId));
        Assert.Equal((Sample.PatientId, "Pat One"), (model.PatientId, model.PatientName));
        Assert.NotNull(model.VisitDate);
    }

    [Fact]
    public async Task NewVisit_get_unknown_patient_is_404()
    {
        _service.GetPatientAsync(default!, default!).ReturnsForAnyArgs(Fail<User>(RecordOutcome.NotFound));
        var c = Doctor;
        Problem(404, c, await c.NewVisit("x"));
    }

    [Fact]
    public async Task NewVisit_post_converts_to_utc_saves_and_redirects()
    {
        _service.CreateEncounterAsync(default!, default!, default!).ReturnsForAnyArgs(RecordResult<Encounter>.Ok(Sample.Encounter()));
        Redirect(await Doctor.NewVisit(VisitForm()), "Visit", Sample.EncounterId);
        await _service.Received(1).CreateEncounterAsync(Sample.Doctor, Sample.PatientId,
            Arg.Is<EncounterInput>(i => i.VisitDateUtc == new DateTime(2026, 3, 10, 9, 0, 0) && i.Vitals.PulseBpm == 70));
    }

    [Fact]
    public async Task NewVisit_post_with_form_errors_is_redisplayed_unsaved()
    {
        var c = Doctor;
        c.ModelState.AddModelError("Notes", "required");
        Assert.Equal("Pat One", Model<EncounterFormViewModel>(await c.NewVisit(VisitForm())).PatientName);
        await _service.DidNotReceiveWithAnyArgs().CreateEncounterAsync(default!, default!, default!);
    }

    [Fact]
    public async Task NewVisit_post_shows_a_service_error_on_the_form()
    {
        _service.CreateEncounterAsync(default!, default!, default!).ReturnsForAnyArgs(Fail<Encounter>(RecordOutcome.Invalid));
        var c = Doctor;
        Model<EncounterFormViewModel>(await c.NewVisit(VisitForm()));
        Assert.Equal("problem", c.ModelState[""]!.Errors.Single().ErrorMessage);
    }

    [Fact]
    public async Task NewVisit_post_denied_is_403()
    {
        _service.CreateEncounterAsync(default!, default!, default!).ReturnsForAnyArgs(Fail<Encounter>(RecordOutcome.AccessDenied));
        var c = Doctor;
        Problem(403, c, await c.NewVisit(VisitForm()));
    }

    [Fact]
    public async Task EditVisit_get_fills_the_form_in_local_time()
    {
        EncounterIs(RecordResult<Encounter>.Ok(Sample.Encounter()));
        var model = Model<EncounterFormViewModel>(await Doctor.EditVisit(Sample.EncounterId));
        Assert.Equal("Cough", model.ChiefComplaint);
        Assert.Equal(new DateTime(2026, 3, 10, 14, 0, 0), model.VisitDate);
    }

    [Fact]
    public async Task EditVisit_get_not_found_is_404()
    {
        EncounterIs(Fail<Encounter>(RecordOutcome.NotFound));
        var c = Doctor;
        Problem(404, c, await c.EditVisit("x"));
    }

    [Theory]
    [InlineData(true), InlineData(false)]
    public async Task EditVisit_get_blocked_goes_back_to_the_visit(bool locked)
    {
        EncounterIs(RecordResult<Encounter>.Ok(Sample.Encounter()));
        if (locked) _clock.Now = Sample.Now.AddDays(2);
        var c = locked ? Doctor : As(Sample.OtherDoctor);
        Redirect(await c.EditVisit(Sample.EncounterId), "Visit", Sample.EncounterId);
        Assert.Contains(locked ? "locked" : "Only Dr. One", (string)c.TempData["StatusMessage"]!);
    }

    [Theory]
    [InlineData(RecordOutcome.Success), InlineData(RecordOutcome.Locked), InlineData(RecordOutcome.NotTreatingDoctor)]
    public async Task EditVisit_post_redirects_to_the_visit(RecordOutcome outcome)
    {
        _service.UpdateEncounterAsync(default!, default!, default!).ReturnsForAnyArgs(
            outcome == RecordOutcome.Success ? RecordResult<Encounter>.Ok(Sample.Encounter()) : Fail<Encounter>(outcome));
        var c = Doctor;
        Redirect(await c.EditVisit(Sample.EncounterId, VisitForm()), "Visit", Sample.EncounterId);
        Assert.Equal(outcome == RecordOutcome.Success ? "Visit record updated." : "problem", c.TempData["StatusMessage"]);
    }

    [Fact]
    public async Task EditVisit_post_form_errors_are_redisplayed_unsaved()
    {
        var c = Doctor;
        c.ModelState.AddModelError("Notes", "required");
        Model<EncounterFormViewModel>(await c.EditVisit(Sample.EncounterId, VisitForm()));
        await _service.DidNotReceiveWithAnyArgs().UpdateEncounterAsync(default!, default!, default!);
    }

    [Fact]
    public async Task EditVisit_post_shows_a_service_error_on_the_form()
    {
        _service.UpdateEncounterAsync(default!, default!, default!).ReturnsForAnyArgs(Fail<Encounter>(RecordOutcome.Invalid));
        var c = Doctor;
        Model<EncounterFormViewModel>(await c.EditVisit(Sample.EncounterId, VisitForm()));
        Assert.False(c.ModelState.IsValid);
    }

    [Fact]
    public async Task EditVisit_post_not_found_is_404()
    {
        _service.UpdateEncounterAsync(default!, default!, default!).ReturnsForAnyArgs(Fail<Encounter>(RecordOutcome.NotFound));
        var c = Doctor;
        Problem(404, c, await c.EditVisit("x", VisitForm()));
    }

    // ---- AddHistory, EditHistory, ResolveHistory

    [Fact]
    public async Task AddHistory_get_prefills_type_and_patient()
    {
        var model = Model<HistoryItemFormViewModel>(await Doctor.AddHistory(Sample.PatientId, HistoryItemType.Surgery));
        Assert.Equal((HistoryItemType.Surgery, "Pat One"), (model.Type, model.PatientName));
    }

    [Fact]
    public async Task AddHistory_get_unknown_patient_is_404()
    {
        _service.GetPatientAsync(default!, default!).ReturnsForAnyArgs(Fail<User>(RecordOutcome.NotFound));
        var c = Doctor;
        Problem(404, c, await c.AddHistory("x"));
    }

    [Fact]
    public async Task AddHistory_post_saves_and_opens_the_history_tab()
    {
        _service.AddHistoryItemAsync(default!, default!, default!).ReturnsForAnyArgs(RecordResult<MedicalHistoryItem>.Ok(Sample.Item()));
        var c = Doctor;
        Assert.Equal("history", Redirect(await c.AddHistory(HistoryForm()), "Record", Sample.PatientId).Fragment);
        Assert.Equal("Allergy \"Penicillin\" added.", c.TempData["StatusMessage"]);
        await _service.Received(1).AddHistoryItemAsync(Sample.Doctor, Sample.PatientId,
            Arg.Is<HistoryItemInput>(i => i.OnsetDateUtc == new DateTime(2020, 5, 1) && i.OnsetDateUtc.Value.Kind == DateTimeKind.Utc));
    }

    [Theory]
    [InlineData(RecordOutcome.Invalid), InlineData(RecordOutcome.Duplicate)]
    public async Task AddHistory_post_shows_a_service_error_on_the_form(RecordOutcome outcome)
    {
        _service.AddHistoryItemAsync(default!, default!, default!).ReturnsForAnyArgs(Fail<MedicalHistoryItem>(outcome));
        var c = Doctor;
        Model<HistoryItemFormViewModel>(await c.AddHistory(HistoryForm()));
        Assert.False(c.ModelState.IsValid);
    }

    [Fact]
    public async Task AddHistory_post_form_errors_are_redisplayed_unsaved()
    {
        var c = Doctor;
        c.ModelState.AddModelError("Severity", "required");
        Model<HistoryItemFormViewModel>(await c.AddHistory(HistoryForm()));
        await _service.DidNotReceiveWithAnyArgs().AddHistoryItemAsync(default!, default!, default!);
    }

    [Fact]
    public async Task AddHistory_post_denied_is_403()
    {
        _service.AddHistoryItemAsync(default!, default!, default!).ReturnsForAnyArgs(Fail<MedicalHistoryItem>(RecordOutcome.AccessDenied));
        var c = Doctor;
        Problem(403, c, await c.AddHistory(HistoryForm()));
    }

    [Fact]
    public async Task EditHistory_get_fills_the_form()
    {
        ItemIs(RecordResult<MedicalHistoryItem>.Ok(Sample.Item()));
        Assert.Equal("Penicillin", Model<HistoryItemFormViewModel>(await Doctor.EditHistory(Sample.ItemId)).Description);
    }

    [Fact]
    public async Task EditHistory_get_not_found_is_404()
    {
        ItemIs(Fail<MedicalHistoryItem>(RecordOutcome.NotFound));
        var c = Doctor;
        Problem(404, c, await c.EditHistory("x"));
    }

    [Theory]
    [InlineData(true), InlineData(false)]
    public async Task EditHistory_get_blocked_goes_back_to_the_record(bool locked)
    {
        ItemIs(RecordResult<MedicalHistoryItem>.Ok(Sample.Item()));
        if (locked) _clock.Now = Sample.Now.AddDays(2);
        var c = locked ? Doctor : As(Sample.OtherDoctor);
        Redirect(await c.EditHistory(Sample.ItemId), "Record", Sample.PatientId);
        Assert.Contains(locked ? "locked" : "Only Dr. One", (string)c.TempData["StatusMessage"]!);
    }

    [Theory]
    [InlineData(RecordOutcome.Success), InlineData(RecordOutcome.Locked), InlineData(RecordOutcome.NotTreatingDoctor)]
    public async Task EditHistory_post_redirects_to_the_record(RecordOutcome outcome)
    {
        _service.UpdateHistoryItemAsync(default!, default!, default!).ReturnsForAnyArgs(
            outcome == RecordOutcome.Success ? RecordResult<MedicalHistoryItem>.Ok(Sample.Item()) : Fail<MedicalHistoryItem>(outcome));
        Redirect(await Doctor.EditHistory(Sample.ItemId, HistoryForm()), "Record", Sample.PatientId);
    }

    [Theory]
    [InlineData(RecordOutcome.Invalid), InlineData(RecordOutcome.Duplicate)]
    public async Task EditHistory_post_shows_a_service_error_on_the_form(RecordOutcome outcome)
    {
        _service.UpdateHistoryItemAsync(default!, default!, default!).ReturnsForAnyArgs(Fail<MedicalHistoryItem>(outcome));
        var c = Doctor;
        Model<HistoryItemFormViewModel>(await c.EditHistory(Sample.ItemId, HistoryForm()));
        Assert.False(c.ModelState.IsValid);
    }

    [Fact]
    public async Task EditHistory_post_form_errors_are_redisplayed_unsaved()
    {
        var c = Doctor;
        c.ModelState.AddModelError("Description", "required");
        Model<HistoryItemFormViewModel>(await c.EditHistory(Sample.ItemId, HistoryForm()));
        await _service.DidNotReceiveWithAnyArgs().UpdateHistoryItemAsync(default!, default!, default!);
    }

    [Fact]
    public async Task EditHistory_post_not_found_is_404()
    {
        _service.UpdateHistoryItemAsync(default!, default!, default!).ReturnsForAnyArgs(Fail<MedicalHistoryItem>(RecordOutcome.NotFound));
        var c = Doctor;
        Problem(404, c, await c.EditHistory("x", HistoryForm()));
    }

    [Theory]
    [InlineData(RecordOutcome.Success), InlineData(RecordOutcome.Locked)]
    public async Task ResolveHistory_redirects_to_the_record(RecordOutcome outcome)
    {
        _service.ResolveHistoryItemAsync(default!, default!).ReturnsForAnyArgs(
            outcome == RecordOutcome.Success ? RecordResult<MedicalHistoryItem>.Ok(Sample.Item()) : Fail<MedicalHistoryItem>(outcome));
        var c = Doctor;
        Redirect(await c.ResolveHistory(Sample.ItemId, Sample.PatientId), "Record", Sample.PatientId);
        Assert.NotNull(c.TempData["StatusMessage"]);
    }

    [Fact]
    public async Task ResolveHistory_not_found_is_404()
    {
        _service.ResolveHistoryItemAsync(default!, default!).ReturnsForAnyArgs(Fail<MedicalHistoryItem>(RecordOutcome.NotFound));
        var c = Doctor;
        Problem(404, c, await c.ResolveHistory("x", Sample.PatientId));
    }
}
