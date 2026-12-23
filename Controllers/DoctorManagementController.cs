using System.Security.Claims;
using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediTrack.Web.Controllers;

[Authorize(Roles = nameof(Role.Admin))]
public sealed class DoctorManagementController : Controller
{
    private readonly IAdminDoctorService _doctors;
    private readonly IDoctorCredentialVerificationService _verification;

    public DoctorManagementController(IAdminDoctorService doctors, IDoctorCredentialVerificationService verification)
    { _doctors = doctors; _verification = verification; }

    [HttpGet]
    public async Task<IActionResult> Index() => View(await BuildModelAsync(new AdminDoctorCreateViewModel()));

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(DoctorManagementViewModel pageModel)
    {
        var model = pageModel.CreateDoctor;
        if (!ModelState.IsValid) return View(await BuildModelAsync(model));
        try
        {
            await _doctors.CreateDoctorAsync(model);
            TempData["StatusMessage"] = "Doctor account created. Its credentials are Pending and require administrator verification.";
            return RedirectToAction(nameof(Index));
        }
        catch (InvalidOperationException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return View(await BuildModelAsync(model));
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Review(DoctorVerificationDecisionViewModel model)
    {
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Please provide a valid verification decision.";
            return RedirectToAction(nameof(Index));
        }
        try
        {
            var adminId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(adminId)) return Forbid();
            var changed = await _verification.ReviewAsync(model.DoctorId, model.Decision, model.Reason, adminId);
            TempData[changed ? "StatusMessage" : "ErrorMessage"] = changed
                ? $"Doctor verification status updated to {model.Decision}."
                : "The doctor profile was not found or its status changed. Refresh and try again.";
        }
        catch (ArgumentException ex) { TempData["ErrorMessage"] = ex.Message; }
        catch (InvalidOperationException ex) { TempData["ErrorMessage"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    private async Task<DoctorManagementViewModel> BuildModelAsync(AdminDoctorCreateViewModel create) => new()
    {
        CreateDoctor = create,
        Doctors = await _verification.GetDoctorsAsync()
    };
}
