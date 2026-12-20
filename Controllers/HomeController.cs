using System.Security.Claims;
using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediTrack.Web.Controllers;

[Authorize]
public class HomeController : Controller
{
    private readonly IProfileService _profiles;
    private readonly IQueueService _queue;

    public HomeController(IProfileService profiles, IQueueService queue)
    {
        _profiles = profiles;
        _queue = queue;
    }

    // GET / — show the signed-in patient's actual profile details on their dashboard.
    public async Task<IActionResult> Index()
    {
        var model = new HomeDashboardViewModel
        {
            Name = User.Identity?.Name ?? "MediTrak user",
            Email = User.FindFirstValue(ClaimTypes.Email) ?? string.Empty,
            Role = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty
        };

        if (User.IsInRole(nameof(Role.Patient)))
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!string.IsNullOrWhiteSpace(userId))
            {
                var profile = await _profiles.GetPatientProfileAsync(userId);
                model.Phone = profile?.Phone;
                model.DateOfBirth = profile?.DateOfBirth;
                model.Address = profile?.Address;
                var queue = await _queue.GetPatientStatusAsync(User.ToRecordActor());
                if (queue.Succeeded)
                    model.TodayQueue = queue.Value;
            }
        }

        return View(model);
    }

    [AllowAnonymous]
    public IActionResult Error() => View();
}
