using System.Security.Claims;
using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace MediTrack.Web.ViewComponents;

/// <summary>
/// Shows a patient, on whatever page they land on after logging in, every unread "Appointment cancelled"
/// notification (sent when a doctor removes a day or a weekly schedule). Each stays until the patient dismisses it.
/// </summary>
public sealed class CancellationNoticesViewComponent : ViewComponent
{
    private readonly INotificationService _notifications;
    private readonly ClinicTime _clinicTime;

    public CancellationNoticesViewComponent(INotificationService notifications, ClinicTime clinicTime)
    {
        _notifications = notifications;
        _clinicTime = clinicTime;
    }

    public async Task<IViewComponentResult> InvokeAsync()
    {
        var userId = HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId) || !HttpContext.User.IsInRole(nameof(Role.Patient)))
            return Content(string.Empty);

        var unread = await _notifications.GetUnreadAsync(userId, NotificationCategory.Appointment, AppointmentNotices.CancelledTitle);
        if (unread.Count == 0)
            return Content(string.Empty);

        return View(new CancellationNoticesViewModel
        {
            ReturnUrl = HttpContext.Request.Path + HttpContext.Request.QueryString,
            Notices = unread.Select(n => new CancellationNotice(n.Id!, n.Message, _clinicTime.Format(n.CreatedAt))).ToList()
        });
    }
}
