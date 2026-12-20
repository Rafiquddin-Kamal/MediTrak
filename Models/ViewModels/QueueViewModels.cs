using MediTrack.Web.Models;
using MediTrack.Web.Services;

namespace MediTrack.Web.Models.ViewModels;

public sealed class QueueCheckInViewModel
{
    public string? SelectedDoctorId { get; set; }
    public List<QueueDoctor> Doctors { get; set; } = [];
    public List<QueueAppointmentItem> Appointments { get; set; } = [];
    public List<QueueEntry> QueueEntries { get; set; } = [];
}

public sealed record QueueAppointmentItem(string Id, string PatientName, string DoctorName,
    string HospitalName, string TimeLabel, string Status);

public sealed class DoctorQueueViewModel
{
    public string DateLabel { get; set; } = string.Empty;
    public List<QueueEntry> Entries { get; set; } = [];
    public int WaitingCount => Entries.Count(e => e.Token.Status == QueueTokenStatus.Waiting);
    public int CalledCount => Entries.Count(e => e.Token.Status == QueueTokenStatus.Called);
}

public sealed class PatientQueueViewModel
{
    public QueueEntry? Entry { get; set; }
    public string Message { get; set; } = string.Empty;
}
