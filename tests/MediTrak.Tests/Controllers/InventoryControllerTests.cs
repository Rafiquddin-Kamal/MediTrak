using System.Reflection;
using MediTrack.Web.Controllers;
using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using NSubstitute;

namespace MediTrack.Tests.Controllers;

public class InventoryControllerTests
{
    private readonly IInventoryService _inventory = Substitute.For<IInventoryService>();
    private readonly IMedicineCatalogService _catalog = Substitute.For<IMedicineCatalogService>();

    public InventoryControllerTests() =>
        _catalog.SearchAsync(default!, default).ReturnsForAnyArgs(PharmacyResult<IReadOnlyList<Medicine>>.Ok([]));

    private static T As<T>(T controller, Role role) where T : Controller
    {
        var http = new DefaultHttpContext { User = Sample.Principal(Sample.ActorWith(role)) };
        controller.ControllerContext = new ControllerContext { HttpContext = http };
        controller.TempData = new TempDataDictionary(http, Substitute.For<ITempDataProvider>());
        return controller;
    }

    private InventoryController Stock => As(new InventoryController(_inventory, _catalog), Role.Pharmacist);
    private MedicineController Catalog(Role role) => As(new MedicineController(_catalog), role);

    [Theory]
    [InlineData(typeof(InventoryController), "Pharmacist"), InlineData(typeof(MedicineController), "Pharmacist,Admin"), InlineData(typeof(PharmacistManagementController), "Admin")]
    public void Controllers_are_limited_to_their_roles(Type controller, string roles) =>
        Assert.Equal(roles, controller.GetCustomAttribute<AuthorizeAttribute>()!.Roles);

    [Theory]
    [InlineData(typeof(InventoryController)), InlineData(typeof(MedicineController)), InlineData(typeof(PharmacistManagementController))]
    public void Every_post_checks_the_antiforgery_token(Type controller) =>
        Assert.All(controller.GetMethods().Where(m => m.GetCustomAttribute<HttpPostAttribute>() is not null),
            m => Assert.NotNull(m.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>()));

    [Theory]
    [InlineData("Edit"), InlineData("SetActive")]
    public void Changing_the_catalog_is_limited_to_admins(string action) =>
        Assert.All(typeof(MedicineController).GetMethods().Where(m => m.Name == action),
            m => Assert.Equal("Admin", m.GetCustomAttribute<AuthorizeAttribute>()!.Roles));

    [Fact]
    public async Task Stock_page_shows_a_problem_when_no_pharmacy_is_assigned()
    {
        _inventory.GetOverviewAsync(default!).ReturnsForAnyArgs(PharmacyResult<StockOverview>.Fail(PharmacyOutcome.NotAssigned, "ask"));
        var controller = Stock;
        Assert.Equal("RecordProblem", Assert.IsType<ViewResult>(await controller.Index()).ViewName);
        Assert.Equal(403, controller.Response.StatusCode);
    }

    [Fact]
    public async Task Refused_dispense_returns_to_the_stock_page_with_the_reason()
    {
        _inventory.DispenseAsync(default!, default!, default).ReturnsForAnyArgs(PharmacyResult<InventoryBatch>.Fail(PharmacyOutcome.Expired, "expired"));
        var controller = Stock;
        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(await controller.Dispense("x", 1)).ActionName);
        Assert.Equal("expired", controller.TempData["ErrorMessage"]);
    }

    [Fact]
    public async Task A_missing_number_never_reaches_the_service()
    {
        var controller = Stock;
        controller.ModelState.AddModelError("newQuantity", "required");
        await controller.Adjust("x", 5, 0);
        await controller.Dispense("x", 0);
        await controller.SetThreshold("x", 0);
        Assert.Empty(_inventory.ReceivedCalls());
        Assert.NotNull(controller.TempData["ErrorMessage"]);
    }

    [Fact]
    public async Task Batch_form_is_shown_again_with_the_service_message()
    {
        _inventory.AddBatchAsync(default!, default!).ReturnsForAnyArgs(PharmacyResult<InventoryBatch>.Fail(PharmacyOutcome.Duplicate, "twice"));
        var controller = Stock;
        var view = Assert.IsType<ViewResult>(await controller.AddBatch(new BatchFormViewModel { MedicineId = "m", BatchNumber = "b", Quantity = 1, ExpiryDate = new DateOnly(2030, 1, 1) }));
        Assert.Equal("AddBatch", view.ViewName);
        Assert.Equal("twice", Assert.Single(controller.ModelState[""]!.Errors).ErrorMessage);
    }

    [Fact]
    public async Task Duplicate_medicine_shows_the_form_again()
    {
        _catalog.AddAsync(default!, default!).ReturnsForAnyArgs(PharmacyResult<Medicine>.Fail(PharmacyOutcome.Duplicate, "twice"));
        Assert.Equal("Form", Assert.IsType<ViewResult>(await Catalog(Role.Pharmacist).Create(new MedicineFormViewModel())).ViewName);
    }

    [Fact]
    public async Task Unknown_medicine_is_a_404()
    {
        _catalog.GetAsync(default!, default!).ReturnsForAnyArgs(PharmacyResult<Medicine>.Fail(PharmacyOutcome.NotFound, "none"));
        var controller = Catalog(Role.Admin);
        await controller.Edit("x");
        Assert.Equal(404, controller.Response.StatusCode);
    }
}
