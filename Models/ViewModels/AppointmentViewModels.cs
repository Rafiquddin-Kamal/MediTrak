using System.ComponentModel.DataAnnotations;

namespace MediTrack.Web.Models.ViewModels;

// F2 – Online Appointment Booking. Display-ready values only: dates are already formatted in clinic time.

/// <summary>Receptionist: choose the patient to book for.</summary>
public sealed class PatientPickerViewModel
{
    [Display(Name = "Search patients by name or email")]
    public string? Query { get; set; }

    public List<PatientListItem> Results { get; set; } = [];
}

/// <summary>Step 1 of booking: choose a doctor.</summary>
public sealed class DoctorPickerViewModel
{
    /// <summary>Set only when a Receptionist books for someone else; carried through every booking link.</summary>
    public string? PatientId { get; set; }
    public string PatientName { get; set; } = string.Empty;
    public string? RescheduleAppointmentId { get; set; }
    public bool ForAnotherPatient => PatientId is not null;
    public List<DoctorListItem> Doctors { get; set; } = [];
}

public sealed record DoctorListItem(string Id, string Name, string Specialty, string Fee);

/// <summary>Step 2 of booking: choose an open slot of one doctor.</summary>
public sealed class SlotPickerViewModel
{
    public string? PatientId { get; set; }
    public string PatientName { get; set; } = string.Empty;
    public string? RescheduleAppointmentId { get; set; }
    public bool ForAnotherPatient => PatientId is not null;
    public string DoctorId { get; set; } = string.Empty;
    public string DoctorName { get; set; } = string.Empty;
    public string Specialty { get; set; } = string.Empty;
    public string Fee { get; set; } = string.Empty;
    public int WindowDays { get; set; }
    public List<SlotDayGroup> Days { get; set; } = [];
    public int OpenCount => Days.Sum(d => d.Slots.Count(s => s.CanBook));
}

/// <summary>Date is the clinic day as yyyy-MM-dd, posted by the "Join waitlist" button (F5).</summary>
public sealed record SlotDayGroup(string DayLabel, List<SlotItem> Slots, string Date = "")
{
    /// <summary>F5: fully booked, and none of the bookings is the patient's own.</summary>
    public bool CanJoinWaitlist => Slots.Count > 0 && Slots.All(s => !s.CanBook && !s.IsYours);
}

/// <summary>A slot button. Only Available slots can be booked; the others are shown greyed out with <see cref="StateLabel"/>.</summary>
public sealed record SlotItem(string SlotId, string TimeLabel, string HospitalName, SlotAvailability Availability = SlotAvailability.Available)
{
    public bool CanBook => Availability == SlotAvailability.Available;
    public bool IsYours => Availability == SlotAvailability.YourBooking;
    public string StateLabel => Availability switch
    {
        SlotAvailability.Booked => "Booked",
        SlotAvailability.OnHold => "On hold",
        SlotAvailability.YourBooking => "Your booking",
        _ => ""
    };
}

/// <summary>What the booking form posts. The service re-checks everything; nothing here is trusted.</summary>
public sealed class BookAppointmentFormModel
{
    [Required]
    public string SlotId { get; set; } = string.Empty;

    /// <summary>Only used to return to the right slot list after a failure.</summary>
    [Required]
    public string DoctorId { get; set; } = string.Empty;

    /// <summary>Receptionist only; a Patient always books for themselves.</summary>
    public string? PatientId { get; set; }
    public string? RescheduleAppointmentId { get; set; }
}

/// <summary>A patient's appointments (their own, or the chosen patient's for a Receptionist).</summary>
public sealed class AppointmentListViewModel
{
    public string? PatientId { get; set; }
    public string PatientName { get; set; } = string.Empty;
    public bool ForAnotherPatient => PatientId is not null;
    public List<AppointmentItem> Upcoming { get; set; } = [];
    public List<AppointmentItem> Past { get; set; } = [];
}

/// <summary>A doctor's appointments for today and the booking window, grouped by day.</summary>
public sealed class DoctorScheduleViewModel
{
    public int WindowDays { get; set; }
    public List<ScheduleDayGroup> Days { get; set; } = [];
    public int AppointmentCount => Days.Sum(d => d.Appointments.Count);
}

/// <summary>Date is the clinic day as yyyy-MM-dd, posted by the "Remove this day" button.</summary>
public sealed record ScheduleDayGroup(string Date, string DayLabel, List<AppointmentItem> Appointments);

public sealed record AppointmentItem(
    string Id,
    string PatientId,
    string DoctorName,
    string PatientName,
    string HospitalName,
    string DateLabel,
    string TimeLabel,
    string Status,
    string StatusCss,
    string BookedBy,
    string? Note = null,
    bool CanConfirm = false, bool CanCancel = false, bool CanReschedule = false, string? VerificationWarning = null,
    string? ConfirmationNote = null, bool CanReview = false, int? MyRating = null);

/// <summary>Unread "Appointment cancelled" notifications shown at the top of every page for a patient.</summary>
public sealed class CancellationNoticesViewModel
{
    public string ReturnUrl { get; set; } = "/";
    public List<CancellationNotice> Notices { get; set; } = [];
}

public sealed record CancellationNotice(string NotificationId, string Message, string SentAt);
