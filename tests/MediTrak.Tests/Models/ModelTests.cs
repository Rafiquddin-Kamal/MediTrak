using System.ComponentModel.DataAnnotations;
using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;

namespace MediTrack.Tests.Models;

public class ClinicalCodesTests
{
    [Theory]
    [InlineData("J06.9"), InlineData("E11"), InlineData("S52.501"), InlineData(" j06.9 "), InlineData("C7A.1")]
    public void IsValidIcd10_accepts(string code) => Assert.True(ClinicalCodes.IsValidIcd10(code));

    [Theory]
    [InlineData(null), InlineData(""), InlineData(" "), InlineData("XYZ"), InlineData("U07.1"), InlineData("J0"), InlineData("J06."), InlineData("J06.12345"), InlineData("J069")]
    public void IsValidIcd10_rejects(string? code) => Assert.False(ClinicalCodes.IsValidIcd10(code));

    [Fact]
    public void NormalizeIcd10_trims_and_upper_cases() => Assert.Equal("J06.9", ClinicalCodes.NormalizeIcd10(" j06.9 "));
}

public class EncounterTests
{
    [Fact]
    public void EditableUntil_is_24_hours_after_creation() =>
        Assert.Equal(Sample.Now.AddHours(24), Sample.Encounter(Sample.Now).EditableUntil);

    [Theory]
    [InlineData(0, false), InlineData(86399, false), InlineData(86400, true)]
    public void IsLocked_from_24_hours_on(int seconds, bool locked) =>
        Assert.Equal(locked, Sample.Encounter(Sample.Now).IsLocked(Sample.Now.AddSeconds(seconds)));

    [Theory]
    [InlineData(Sample.DoctorId, 1, true), InlineData(Sample.OtherDoctorId, 1, false), InlineData(Sample.DoctorId, 24, false)]
    public void CanBeEditedBy_author_inside_the_window(string doctor, int hours, bool expected) =>
        Assert.Equal(expected, Sample.Encounter(Sample.Now).CanBeEditedBy(doctor, Sample.Now.AddHours(hours)));
}

public class MedicalHistoryItemTests
{
    [Theory]
    [InlineData(Sample.DoctorId, 0, HistoryItemStatus.Active, true), InlineData(Sample.OtherDoctorId, 0, HistoryItemStatus.Active, false)]
    [InlineData(Sample.DoctorId, 23, HistoryItemStatus.Active, false), InlineData(Sample.DoctorId, 0, HistoryItemStatus.Resolved, false)]
    public void CanBeEditedBy_author_while_active_inside_the_window(string doctor, int hoursLater, HistoryItemStatus status, bool expected)
    {
        var item = Sample.Item(); // created one hour before Now
        item.Status = status;
        Assert.Equal(expected, item.CanBeEditedBy(doctor, Sample.Now.AddHours(hoursLater)));
    }

    [Fact]
    public void EditableUntil_is_24_hours_after_creation() => Assert.Equal(Sample.Now.AddHours(23), Sample.Item().EditableUntil);

    [Fact]
    public void Normalize_trims_and_lower_cases() => Assert.Equal("penicillin", MedicalHistoryItem.Normalize("  PeniCillin "));
}

public class VitalSignsTests
{
    [Theory]
    [InlineData(70.0, 175.0, 22.9), InlineData(null, 175.0, null), InlineData(70.0, null, null), InlineData(70.0, 0.0, null)]
    public void Bmi_needs_weight_and_height(double? kg, double? cm, double? bmi) =>
        Assert.Equal(bmi, new VitalSigns { WeightKg = kg, HeightCm = cm }.Bmi);

    [Fact]
    public void IsEmpty_only_without_any_value()
    {
        Assert.True(new VitalSigns().IsEmpty);
        VitalSigns[] filled =
        [
            new() { TemperatureC = 37 }, new() { PulseBpm = 70 }, new() { SystolicBp = 120 }, new() { DiastolicBp = 80 },
            new() { RespiratoryRate = 15 }, new() { SpO2 = 98 }, new() { WeightKg = 70 }, new() { HeightCm = 170 }
        ];
        Assert.All(filled, v => Assert.False(v.IsEmpty));
    }
}

public class FormValidationTests
{
    private static bool IsValid(object model) =>
        Validator.TryValidateObject(model, new ValidationContext(model), new List<ValidationResult>(), validateAllProperties: true);

    private static EncounterFormViewModel Visit() => new()
    {
        PatientId = Sample.PatientId, VisitDate = Sample.Now, ChiefComplaint = "Cough", Notes = "Dry",
        DiagnosisCode = "J06.9", DiagnosisDescription = "URTI"
    };

    [Fact]
    public void Visit_form_accepts_valid_input() => Assert.True(IsValid(Visit()));

    [Theory]
    [InlineData(120, null, false), InlineData(null, 80, false), InlineData(80, 120, false), InlineData(120, 80, true), InlineData(null, null, true)]
    public void Visit_form_Validate_checks_blood_pressure(int? systolic, int? diastolic, bool valid)
    {
        var form = Visit();
        (form.SystolicBp, form.DiastolicBp) = (systolic, diastolic);
        Assert.Equal(valid, IsValid(form));
    }

    [Fact]
    public void Visit_form_rejects_bad_code_and_missing_date()
    {
        var badCode = Visit(); badCode.DiagnosisCode = "XYZ";
        var noDate = Visit(); noDate.VisitDate = null;
        Assert.False(IsValid(badCode));
        Assert.False(IsValid(noDate));
    }

    [Theory]
    [InlineData(HistoryItemType.Allergy, null, false), InlineData(HistoryItemType.Allergy, AllergySeverity.Mild, true), InlineData(HistoryItemType.Surgery, null, true)]
    public void History_form_Validate_needs_severity_for_allergies(HistoryItemType type, AllergySeverity? severity, bool valid) =>
        Assert.Equal(valid, IsValid(new HistoryItemFormViewModel { PatientId = Sample.PatientId, Type = type, Description = "x", Severity = severity }));
}

public class AppointmentTests
{
    [Theory]
    [InlineData(AppointmentStatus.Booked, true), InlineData(AppointmentStatus.Confirmed, true),
     InlineData(AppointmentStatus.CheckedIn, true), InlineData(AppointmentStatus.InConsultation, true),
     InlineData(AppointmentStatus.Completed, false), InlineData(AppointmentStatus.Cancelled, false), InlineData(AppointmentStatus.NoShow, false)]
    public void Only_statuses_that_hold_the_slot_are_active(AppointmentStatus status, bool active) =>
        Assert.Equal(active, Appointment.IsActiveStatus(status));

    [Fact]
    public void All_F11_statuses_are_defined_now() =>
        Assert.Equal(["Booked", "Confirmed", "CheckedIn", "InConsultation", "Completed", "Cancelled", "NoShow"], Enum.GetNames<AppointmentStatus>());

    [Fact]
    public void ClinicDate_is_formatted_the_same_in_every_culture()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("ar-SA"); // non-Gregorian calendar
            Assert.Equal("2026-03-11", Appointment.ToClinicDate(new DateTime(2026, 3, 11, 0, 30, 0)));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void New_appointment_starts_booked_active_and_never_rescheduled()
    {
        var a = new Appointment();
        Assert.Equal(AppointmentStatus.Booked, a.Status);
        Assert.True(a.IsActive);
        Assert.Equal(0, a.RescheduleCount);
    }

    [Fact]
    public void Booking_form_requires_a_slot_and_a_doctor()
    {
        var errors = new List<ValidationResult>();
        var form = new BookAppointmentFormModel { SlotId = "", DoctorId = "" };
        Assert.False(Validator.TryValidateObject(form, new ValidationContext(form), errors, true));
        Assert.Equal(2, errors.Count);
    }
}
