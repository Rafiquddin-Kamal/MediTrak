namespace MediTrack.Web.Models.ViewModels;

public sealed record AdminDoctorLeaveItem(string CaseId, string PatientName, string PatientEmail, string DoctorName, string HospitalName,
    DateTime OriginalStartUtc, string Reason, DateTime DeadlineUtc, DateTime? EscalatedAt);
