using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;

namespace MediTrack.Tests.Repositories;

[Collection("mongo")]
public sealed class DoctorCredentialVerificationRepositoryTests(MongoFixture mongo)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string NewId() => ObjectId.GenerateNewId().ToString();

    [Fact]
    public async Task Conditional_review_updates_only_the_expected_status()
    {
        var doctorId = NewId();
        await mongo.Context.DoctorProfiles.InsertOneAsync(new DoctorProfile
        {
            Id = doctorId, Specialty = "F6 Test", LicenceNumber = "F6-" + Guid.NewGuid().ToString("N"),
            VerificationStatus = DoctorVerificationStatus.Pending, CreatedAt = DateTime.UtcNow
        }, cancellationToken: Ct);
        var repo = new DoctorProfileRepository(mongo.Context);

        Assert.True(await repo.TryUpdateVerificationAsync(doctorId, DoctorVerificationStatus.Pending,
            DoctorVerificationStatus.Approved, null, NewId(), DateTime.UtcNow));
        Assert.False(await repo.TryUpdateVerificationAsync(doctorId, DoctorVerificationStatus.Pending,
            DoctorVerificationStatus.Rejected, "stale decision", NewId(), DateTime.UtcNow));
        Assert.Equal(DoctorVerificationStatus.Approved,
            (await repo.GetByUserIdAsync(doctorId))!.VerificationStatus);
    }

    [Fact]
    public async Task Expired_approved_query_excludes_pending_and_nonexpired_profiles()
    {
        var expiredId = NewId();
        var pendingId = NewId();
        var currentId = NewId();
        var today = DateTime.UtcNow.Date;
        await mongo.Context.DoctorProfiles.InsertManyAsync(new[]
        {
            new DoctorProfile { Id = expiredId, LicenceNumber = "F6-" + Guid.NewGuid().ToString("N"), VerificationStatus = DoctorVerificationStatus.Approved, LicenceExpiryDate = today.AddDays(-1), CreatedAt = today },
            new DoctorProfile { Id = pendingId, LicenceNumber = "F6-" + Guid.NewGuid().ToString("N"), VerificationStatus = DoctorVerificationStatus.Pending, LicenceExpiryDate = today.AddDays(-5), CreatedAt = today },
            new DoctorProfile { Id = currentId, LicenceNumber = "F6-" + Guid.NewGuid().ToString("N"), VerificationStatus = DoctorVerificationStatus.Approved, LicenceExpiryDate = today, CreatedAt = today }
        }, cancellationToken: Ct);

        var expired = await new DoctorProfileRepository(mongo.Context).GetExpiredApprovedAsync(today);

        Assert.Contains(expired, p => p.Id == expiredId);
        Assert.DoesNotContain(expired, p => p.Id == pendingId);
        Assert.DoesNotContain(expired, p => p.Id == currentId);
    }

    [Fact]
    public async Task Flags_only_future_active_booked_or_confirmed_appointments_once()
    {
        var doctorId = NewId();
        var now = DateTime.UtcNow;
        var booked = new Appointment { Id = NewId(), SlotId = NewId(), PatientId = NewId(), DoctorId = doctorId, HospitalId = NewId(), BookedByUserId = NewId(), StartUtc = now.AddHours(1), EndUtc = now.AddHours(1.5), Status = AppointmentStatus.Booked, IsActive = true };
        var confirmed = new Appointment { Id = NewId(), SlotId = NewId(), PatientId = NewId(), DoctorId = doctorId, HospitalId = NewId(), BookedByUserId = NewId(), StartUtc = now.AddHours(2), EndUtc = now.AddHours(2.5), Status = AppointmentStatus.Confirmed, IsActive = true };
        var checkedIn = new Appointment { Id = NewId(), SlotId = NewId(), PatientId = NewId(), DoctorId = doctorId, HospitalId = NewId(), BookedByUserId = NewId(), StartUtc = now.AddHours(3), EndUtc = now.AddHours(3.5), Status = AppointmentStatus.CheckedIn, IsActive = true };
        var past = new Appointment { Id = NewId(), SlotId = NewId(), PatientId = NewId(), DoctorId = doctorId, HospitalId = NewId(), BookedByUserId = NewId(), StartUtc = now.AddMinutes(-1), EndUtc = now.AddMinutes(29), Status = AppointmentStatus.Booked, IsActive = true };
        await mongo.Context.Appointments.InsertManyAsync([booked, confirmed, checkedIn, past], cancellationToken: Ct);
        var repo = new AppointmentRepository(mongo.Context);

        var flagged = await repo.FlagUpcomingForDoctorAsync(doctorId, now, "Licence expired", now);
        var secondPass = await repo.FlagUpcomingForDoctorAsync(doctorId, now, "Licence expired", now);

        Assert.Equal(new[] { booked.Id, confirmed.Id }.Order(), flagged.Select(a => a.Id).Order());
        Assert.Empty(secondPass);
        Assert.Null((await repo.GetByIdAsync(checkedIn.Id!))!.DoctorVerificationIssue);
        Assert.Null((await repo.GetByIdAsync(past.Id!))!.DoctorVerificationIssue);
    }
}
