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

public class PharmacyOrderControllerTests
{
    private readonly IPharmacyOrderService _orders = Substitute.For<IPharmacyOrderService>();
    private readonly PharmacyOrderController _controller;

    public PharmacyOrderControllerTests()
    {
        var http = new DefaultHttpContext { User = Sample.Principal(Sample.ActorWith(Role.Pharmacist)) };
        _controller = new PharmacyOrderController(_orders, new ClinicTime("Asia/Dhaka"))
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new TempDataDictionary(http, Substitute.For<ITempDataProvider>())
        };
        _orders.VerifyAsync(default!, default).ReturnsForAnyArgs(PharmacyResult<FillOverview>.Ok(new FillOverview(new Pharmacy(), new Prescription(),
            [new FillItem(new PrescriptionItem { MedicineId = "a", Quantity = 10 }, [new DispenseOption("a", "A", 6, false)]), new FillItem(new PrescriptionItem { MedicineId = "b", Quantity = 5 }, [])])));
    }

    [Fact]
    public void Every_action_names_its_role_and_posts_are_protected()
    {
        var actions = typeof(PharmacyOrderController).GetMethods().Where(m => m.DeclaringType == typeof(PharmacyOrderController)).ToList();
        Assert.All(actions, m => Assert.Equal(m.Name == "Mine" ? "Patient" : "Pharmacist", m.GetCustomAttribute<AuthorizeAttribute>()!.Roles));
        Assert.All(actions.Where(m => m.GetCustomAttribute<HttpPostAttribute>() is not null), m => Assert.NotNull(m.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>()));
        Assert.Equal("Patient,Doctor", typeof(PharmacyMatchingController).GetCustomAttribute<AuthorizeAttribute>()!.Roles);
    }

    [Fact]
    public async Task Form_suggests_what_is_open_and_in_stock()
    {
        var model = Assert.IsType<FillFormViewModel>(Assert.IsType<ViewResult>(await _controller.Verify("x")).Model);
        Assert.Equal([6, 0], model.Lines.Select(l => l.Quantity));
    }

    [Fact]
    public async Task Refused_fill_shows_the_form_again_with_the_entered_quantity()
    {
        _orders.FillAsync(default!, default, default!).ReturnsForAnyArgs(PharmacyResult<PharmacyOrder>.Fail(PharmacyOutcome.InsufficientStock, "short"));
        var view = Assert.IsType<ViewResult>(await _controller.Fill(new FillFormViewModel { Code = "x", Lines = [new FillLineForm { PrescribedMedicineId = "a", MedicineId = "a", Quantity = 9 }] }));
        Assert.Equal("Fill", view.ViewName);
        Assert.Equal(9, ((FillFormViewModel)view.Model!).Lines[0].Quantity);
        Assert.Equal("short", _controller.ModelState[string.Empty]!.Errors[0].ErrorMessage);
    }

    [Fact]
    public async Task Wrong_code_returns_to_the_code_form()
    {
        _orders.VerifyAsync(default!, default).ReturnsForAnyArgs(PharmacyResult<FillOverview>.Fail(PharmacyOutcome.NotFound, "wrong"));
        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(await _controller.Verify("x")).ActionName);
        Assert.Equal("wrong", _controller.TempData["ErrorMessage"]);
    }
}
