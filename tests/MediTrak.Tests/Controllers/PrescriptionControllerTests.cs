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

public class PrescriptionControllerTests
{
    private readonly IPrescriptionService _service = Substitute.For<IPrescriptionService>();
    private readonly PrescriptionController _controller;

    public PrescriptionControllerTests()
    {
        var http = new DefaultHttpContext { User = Sample.Principal(Sample.Doctor) };
        _controller = new PrescriptionController(_service, Substitute.For<IPrescriptionPdf>(), new ClinicTime("Asia/Dhaka"))
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new TempDataDictionary(http, Substitute.For<ITempDataProvider>())
        };
        _service.GetNewDraftAsync(default!, default!).ReturnsForAnyArgs(
            PharmacyResult<PrescriptionDraft>.Ok(new PrescriptionDraft(Sample.Encounter(), "Pat One", [], null)));
    }

    [Fact]
    public void Roles_and_antiforgery_are_declared()
    {
        Assert.Equal("Doctor,Patient", typeof(PrescriptionController).GetCustomAttribute<AuthorizeAttribute>()!.Roles);
        var methods = typeof(PrescriptionController).GetMethods();
        Assert.All(methods.Where(m => m.Name is "Create" or "Edit"), m => Assert.Equal("Doctor", m.GetCustomAttribute<AuthorizeAttribute>()!.Roles));
        Assert.All(methods.Where(m => m.GetCustomAttribute<HttpPostAttribute>() is not null), m => Assert.NotNull(m.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>()));
    }

    [Fact]
    public async Task Unacknowledged_alerts_are_shown_on_the_form_with_the_entered_items()
    {
        _service.CreateAsync(default!, default!, default!, default!).ReturnsForAnyArgs(new PharmacyResult<PrescriptionSave>(
            PharmacyOutcome.NeedsAcknowledgement, new PrescriptionSave(null, [new InteractionAlert { Key = "a" }]), "Read them"));
        var model = new PrescriptionFormViewModel { EncounterId = Sample.EncounterId, Items = [new PrescriptionItemForm { MedicineId = "m", Quantity = 3 }, new PrescriptionItemForm()] };

        var view = Assert.IsType<ViewResult>(await _controller.Create(model));

        Assert.Equal("Form", view.ViewName);
        Assert.Equal("a", Assert.Single(model.Alerts).Key);
        Assert.Equal(3, model.Items[0].Quantity);
        // The empty second row is not sent to the service.
        await _service.Received(1).CreateAsync(Arg.Any<RecordActor>(), Sample.EncounterId,
            Arg.Is<IReadOnlyList<PrescriptionItemInput>>(i => i.Count == 1 && i[0].Quantity == 3), Arg.Any<IReadOnlyCollection<string>>());
    }

    [Fact]
    public async Task Visit_without_a_prescription_opens_the_form_for_a_doctor_only()
    {
        _service.GetForVisitAsync(default!, default!).ReturnsForAnyArgs(PharmacyResult<Prescription>.Fail(PharmacyOutcome.NotFound, "none"));
        Assert.Equal("Create", Assert.IsType<RedirectToActionResult>(await _controller.ForVisit(Sample.EncounterId)).ActionName);
        _controller.HttpContext.User = Sample.Principal(Sample.Patient);
        Assert.Equal("RecordProblem", Assert.IsType<ViewResult>(await _controller.ForVisit(Sample.EncounterId)).ViewName);
        Assert.Equal(404, _controller.Response.StatusCode);
    }

    [Fact]
    public async Task Pdf_of_another_patient_is_refused()
    {
        _service.GetAsync(default!, default!).ReturnsForAnyArgs(PharmacyResult<PrescriptionDetails>.Fail(PharmacyOutcome.AccessDenied, "no"));
        Assert.IsType<ViewResult>(await _controller.Pdf(Sample.UnknownId));
        Assert.Equal(403, _controller.Response.StatusCode);
    }
}
