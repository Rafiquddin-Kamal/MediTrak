namespace MediTrack.Web.Data;

/// <summary>Names of the F2 unique indexes, shared by DbSeeder, the repository (to tell duplicate-key errors apart) and setup-database.js.</summary>
public static class AppointmentIndexes
{
    public const string PatientDoctorDay = "ux_appointments_patient_doctor_day";
    public const string ActiveSlot = "ux_appointments_active_slot";
}
