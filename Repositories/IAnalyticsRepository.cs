using MediTrack.Web.Models;

namespace MediTrack.Web.Repositories;

public record DepartmentCount(string? HospitalName, string? DepartmentName, int Appointments);

/// <summary>Hour is the clinic-local starting hour, 0–23.</summary>
public record HourCount(int Hour, int Appointments);

public record MedicineCount(string Name, string GenericName, int Prescriptions, int Units);

/// <summary>F20 – the aggregations behind the dashboard. Every range includes fromUtc and excludes toUtc.</summary>
public interface IAnalyticsRepository
{
    /// <summary>Appointments per status, by start time. A status without appointments is left out.</summary>
    Task<Dictionary<AppointmentStatus, int>> CountByStatusAsync(DateTime fromUtc, DateTime toUtc);

    /// <summary>Appointments that were not cancelled, by the doctor's current department, most first. Names are null if there is none.</summary>
    Task<List<DepartmentCount>> CountByDepartmentAsync(DateTime fromUtc, DateTime toUtc);

    /// <summary>Appointments that were not cancelled, by local starting hour, in hour order. Hours without any are left out.</summary>
    Task<List<HourCount>> CountByHourAsync(DateTime fromUtc, DateTime toUtc, TimeSpan utcOffset);

    /// <summary>The most prescribed medicines. Only the latest version of each prescription counts.</summary>
    Task<List<MedicineCount>> TopMedicinesAsync(DateTime fromUtc, DateTime toUtc, int limit);
}
