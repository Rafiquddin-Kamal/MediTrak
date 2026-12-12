using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace MediTrack.Web.Controllers;

[Authorize]
public sealed class NotificationController : Controller
{
    private readonly INotificationService _notifications;
    private readonly ClinicTime _clinicTime;

    public NotificationController(INotificationService notifications, ClinicTime clinicTime)
    {
        _notifications = notifications;
        _clinicTime = clinicTime;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Challenge();

        var notifications = await _notifications.GetInboxAsync(userId);
        var model = new NotificationInboxViewModel
        {
            UnreadCount = await _notifications.GetUnreadCountAsync(userId),
            Notifications = notifications.Select(n => new NotificationItemViewModel
            {
                Id = n.Id!,
                Category = n.Category.ToString(),
                Title = n.Title,
                Message = n.Message,
                ActionUrl = n.ActionUrl,
                IsRead = n.IsRead,
                CreatedAt = _clinicTime.Format(n.CreatedAt)
            }).ToList()
        };

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkAsRead(string id, string? returnUrl)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Challenge();

        await _notifications.MarkAsReadAsync(userId, id);
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
            return LocalRedirect(returnUrl);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkAllAsRead()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Challenge();

        await _notifications.MarkAllAsReadAsync(userId);
        return RedirectToAction(nameof(Index));
    }
}
