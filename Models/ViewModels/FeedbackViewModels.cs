namespace MediTrack.Web.Models.ViewModels;

public sealed class FeedbackFormViewModel
{
    public string AppointmentId { get; set; } = string.Empty;
    public int Rating { get; set; }
    public string? Comment { get; set; }
    public string DoctorName { get; set; } = string.Empty;
    public string VisitDate { get; set; } = string.Empty;
}

public sealed record ReviewRow(int Rating, string? Comment, string Date);

public sealed class DoctorReviewsViewModel
{
    public string DoctorId { get; set; } = string.Empty;
    public string DoctorName { get; set; } = string.Empty;
    public bool IsOwn { get; set; }
    public string Summary { get; set; } = string.Empty;
    public List<ReviewRow> Reviews { get; set; } = [];
    public int Page { get; set; }
    public bool HasMore { get; set; }
}

public sealed record ModerationRow(string Id, int Rating, string? Comment, string Date, string PatientName, string DoctorName, string? History);

public sealed class ModerationViewModel
{
    public bool Hidden { get; set; }
    public List<ModerationRow> Reviews { get; set; } = [];
    public int Page { get; set; }
    public bool HasMore { get; set; }
}
