using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediTrack.Web.Controllers;

/// <summary>F15 – the shared medicine catalog. Rules are in IMedicineCatalogService.</summary>
[Authorize(Roles = "Pharmacist,Admin")]
public sealed class MedicineController : Controller
{
    private readonly IMedicineCatalogService _catalog;

    public MedicineController(IMedicineCatalogService catalog) => _catalog = catalog;

    // GET /Medicine?query=...
    [HttpGet]
    public async Task<IActionResult> Index(string? query)
    {
        var actor = User.ToRecordActor();
        var result = await _catalog.SearchAsync(actor, query);
        if (!result.Succeeded) return this.PharmacyProblem(result);
        return View(new MedicineCatalogViewModel { Query = query, IsAdmin = actor.Role == Role.Admin, Medicines = result.Value! });
    }

    [HttpGet]
    public IActionResult Create() => View("Form", new MedicineFormViewModel());

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(MedicineFormViewModel model)
    {
        model.Id = null;
        if (!ModelState.IsValid) return View("Form", model);
        return Saved(await _catalog.AddAsync(User.ToRecordActor(), ToInput(model)), model, "added to the catalog");
    }

    [HttpGet, Authorize(Roles = "Admin")]
    public async Task<IActionResult> Edit(string id)
    {
        var result = await _catalog.GetAsync(User.ToRecordActor(), id);
        if (!result.Succeeded) return this.PharmacyProblem(result);
        var m = result.Value!;
        return View("Form", new MedicineFormViewModel { Id = m.Id, GenericName = m.GenericName, BrandName = m.BrandName, Strength = m.Strength, Form = m.Form, DrugGroup = m.DrugGroup });
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Admin")]
    public async Task<IActionResult> Edit(string id, MedicineFormViewModel model)
    {
        model.Id = id;
        if (!ModelState.IsValid) return View("Form", model);
        return Saved(await _catalog.UpdateAsync(User.ToRecordActor(), id, ToInput(model)), model, "updated");
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Admin")]
    public async Task<IActionResult> SetActive(string id, bool isActive)
    {
        var result = await _catalog.SetActiveAsync(User.ToRecordActor(), id, isActive);
        if (!result.Succeeded) return this.PharmacyProblem(result);
        TempData["StatusMessage"] = $"{result.Value!.BrandName} {result.Value.Strength} {(isActive ? "restored" : "discontinued")}.";
        return RedirectToAction(nameof(Index));
    }

    private IActionResult Saved(PharmacyResult<Medicine> result, MedicineFormViewModel model, string done)
    {
        if (result.Outcome is PharmacyOutcome.Invalid or PharmacyOutcome.Duplicate)
        {
            ModelState.AddModelError(string.Empty, result.Message!);
            return View("Form", model);
        }
        if (!result.Succeeded) return this.PharmacyProblem(result);
        TempData["StatusMessage"] = $"{result.Value!.BrandName} {result.Value.Strength} {done}.";
        return RedirectToAction(nameof(Index));
    }

    private static MedicineInput ToInput(MedicineFormViewModel m) => new(m.GenericName, m.BrandName, m.Strength, m.Form, m.DrugGroup);
}
