namespace MediTrack.Web.Models.ViewModels;

public sealed class NotificationInboxViewModel
{
    public long UnreadCount { get; set; }
    public List<NotificationItemViewModel> Notifications { get; set; } = [];
}

public sealed class NotificationItemViewModel
{
    public string Id { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? ActionUrl { get; set; }
    public bool IsRead { get; set; }
    public string CreatedAt { get; set; } = string.Empty;
}
