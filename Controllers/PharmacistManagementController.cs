using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediTrack.Web.Controllers;

/// <summary>F15 – an admin sets which pharmacy each pharmacist works at.</summary>
[Authorize(Roles = "Admin")]
public sealed class PharmacistManagementController : Controller
{
    private readonly IInventoryService _inventory;

    public PharmacistManagementController(IInventoryService inventory) => _inventory = inventory;

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var result = await _inventory.GetAssignmentsAsync(User.ToRecordActor());
        if (!result.Succeeded) return this.PharmacyProblem(result);
        return View(new PharmacistManagementViewModel
        {
            Pharmacists = result.Value!.Pharmacists.Select(p => new PharmacistRow(p.Pharmacist.Id!, p.Pharmacist.Name, p.Pharmacist.Email, p.PharmacyId)).ToList(),
            Pharmacies = result.Value.Pharmacies
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Assign(string userId, string pharmacyId)
    {
        var result = await _inventory.AssignPharmacistAsync(User.ToRecordActor(), userId, pharmacyId);
        if (result.Succeeded) TempData["StatusMessage"] = $"Pharmacist assigned to {result.Value!.Name}.";
        else TempData["ErrorMessage"] = result.Message;
        return RedirectToAction(nameof(Index));
    }
}
