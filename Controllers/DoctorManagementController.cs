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

    public DoctorManagementController(IAdminDoctorService doctors) => _doctors = doctors;

    [HttpGet]
    public IActionResult Index() => View(new AdminDoctorCreateViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(AdminDoctorCreateViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        try
        {
            await _doctors.CreateDoctorAsync(model);
            TempData["StatusMessage"] = "Doctor account created and approved successfully.";
            return RedirectToAction(nameof(Index));
        }
        catch (InvalidOperationException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return View(model);
        }
    }
}
