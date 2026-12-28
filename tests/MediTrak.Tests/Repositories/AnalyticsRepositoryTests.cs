using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;

namespace MediTrack.Tests.Repositories;

/// <summary>F20. Each test uses its own year, because all repository tests share one database.</summary>
[Collection("mongo")]
public sealed class AnalyticsRepositoryTests(MongoFixture fixture)
{
    private AnalyticsRepository Repository => new(fixture.Context);
    private static string NewId() => ObjectId.GenerateNewId().ToString();
    private static DateTime At(int year, int day, int hour, int minute = 0) => new(year, 1, day, hour, minute, 0, DateTimeKind.Utc);

    private Task Add(DateTime start, AppointmentStatus status = AppointmentStatus.Completed, string? doctor = null) =>
        fixture.Context.Appointments.InsertOneAsync(new Appointment
        {
            SlotId = NewId(), PatientId = NewId(), DoctorId = doctor ?? NewId(), HospitalId = NewId(), BookedByUserId = NewId(),
            StartUtc = start, EndUtc = start.AddMinutes(20), ClinicDate = "x", Status = status, IsActive = false
        });

    [Fact]
    public async Task Status_counts_include_the_start_and_exclude_the_end()
    {
        await Add(At(2031, 1, 0));
        await Add(At(2031, 1, 23, 59), AppointmentStatus.NoShow);
        await Add(At(2031, 2, 0));
        var counts = await Repository.CountByStatusAsync(At(2031, 1, 0), At(2031, 2, 0));
        Assert.Equal(new Dictionary<AppointmentStatus, int> { [AppointmentStatus.Completed] = 1, [AppointmentStatus.NoShow] = 1 }, counts);
        Assert.Empty(await Repository.CountByStatusAsync(At(2031, 5, 0), At(2031, 6, 0)));
    }

    [Fact]
    public async Task Hours_are_local_and_cancelled_appointments_are_left_out()
    {
        await Add(At(2032, 1, 4));        // 10:00 in Dhaka
        await Add(At(2032, 1, 4, 40));    // 10:40
        await Add(At(2032, 1, 19));       // 01:00 the next day
        await Add(At(2032, 1, 6), AppointmentStatus.Cancelled);
        Assert.Equal([new HourCount(1, 1), new HourCount(10, 2)],
            await Repository.CountByHourAsync(At(2032, 1, 0), At(2032, 2, 0), TimeSpan.FromHours(6)));
    }

    [Fact]
    public async Task Departments_come_from_the_doctors_profile()
    {
        var db = fixture.Context;
        var (hospital, department, first, second) = (NewId(), NewId(), NewId(), NewId());
        await db.Hospitals.InsertOneAsync(new Hospital { Id = hospital, Name = "H " + hospital }, cancellationToken: TestContext.Current.CancellationToken);
        await db.Departments.InsertOneAsync(new Department { Id = department, HospitalId = hospital, Name = "Cardiology", Code = "CAR" }, cancellationToken: TestContext.Current.CancellationToken);
        foreach (var doctor in new[] { first, second })
            await db.DoctorProfiles.InsertOneAsync(new DoctorProfile { Id = doctor, DepartmentId = department, LicenceNumber = doctor }, cancellationToken: TestContext.Current.CancellationToken);
        await Add(At(2033, 1, 4), doctor: first);
        await Add(At(2033, 1, 5), AppointmentStatus.Booked, first);
        await Add(At(2033, 1, 4), doctor: second);
        await Add(At(2033, 1, 4), AppointmentStatus.Cancelled, second);
        await Add(At(2033, 1, 4));   // a doctor without a profile

        Assert.Equal([new DepartmentCount("H " + hospital, "Cardiology", 3), new DepartmentCount(null, null, 1)],
            await Repository.CountByDepartmentAsync(At(2033, 1, 0), At(2033, 2, 0)));
    }

    [Fact]
    public async Task Top_medicines_count_latest_prescriptions_only()
    {
        var (napa, seclo) = (NewId(), NewId());
        PrescriptionItem Item(string id, int quantity) => new() { MedicineId = id, BrandName = id == napa ? "Napa" : "Seclo", Strength = "1 mg", GenericName = "g", Quantity = quantity };
        Task Prescribe(bool latest, params PrescriptionItem[] items) => fixture.Context.Prescriptions.InsertOneAsync(new Prescription
        {
            EncounterId = NewId(), PatientId = NewId(), DoctorId = NewId(), IsLatest = latest, CreatedAt = At(2034, 1, 5),
            VerificationCode = Prescription.NewVerificationCode(), Items = [.. items]
        });
        await Prescribe(true, Item(napa, 10), Item(seclo, 100));
        await Prescribe(true, Item(napa, 5));
        await Prescribe(false, Item(seclo, 1), Item(napa, 1));

        Assert.Equal([new MedicineCount("Napa 1 mg", "g", 2, 15), new MedicineCount("Seclo 1 mg", "g", 1, 100)],
            await Repository.TopMedicinesAsync(At(2034, 1, 0), At(2034, 2, 0), 10));
        Assert.Single(await Repository.TopMedicinesAsync(At(2034, 1, 0), At(2034, 2, 0), 1));
    }
}
