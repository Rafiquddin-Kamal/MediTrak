using MediTrack.Web.Services;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace MediTrack.Web.ViewComponents;

public sealed class NotificationBellViewComponent : ViewComponent
{
    private readonly INotificationService _notifications;

    public NotificationBellViewComponent(INotificationService notifications)
    {
        _notifications = notifications;
    }

    public async Task<IViewComponentResult> InvokeAsync()
    {
        var userId = HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
            return View(0L);

        var unreadCount = await _notifications.GetUnreadCountAsync(userId);
        return View(unreadCount);
    }
}
