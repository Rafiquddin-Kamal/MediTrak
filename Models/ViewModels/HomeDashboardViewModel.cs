using MediTrack.Web.Services;

namespace MediTrack.Web.Models.ViewModels;

public sealed class HomeDashboardViewModel
{
    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public DateTime? DateOfBirth { get; set; }
    public string? Address { get; set; }
    public QueueEntry? TodayQueue { get; set; }
}
