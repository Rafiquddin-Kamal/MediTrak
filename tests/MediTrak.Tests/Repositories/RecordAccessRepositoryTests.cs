using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace MediTrack.Tests.Repositories;

[Collection("mongo")]
public sealed class RecordAccessRepositoryTests(MongoFixture mongo)
{
    private readonly string _patient = NewId();
    private readonly string _doctor = NewId();

    private static string NewId() => ObjectId.GenerateNewId().ToString();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private AccessLog Entry(DateTime at, RecordArea area = RecordArea.HealthRecord, string? actor = null, string? patient = null) => new()
    {
        PatientId = patient ?? _patient, ActorId = actor ?? _doctor, ActorName = "Dr", ActorRole = Role.Doctor, Area = area, Allowed = true, Basis = AccessBasis.Consent, At = at
    };

    [Fact]
    public async Task A_new_decision_replaces_the_old_one()
    {
        var repo = new RecordAccessRepository(mongo.Context);
        Assert.Null(await repo.GetConsentAsync(_patient, _doctor));
        await repo.SetConsentAsync(_patient, _doctor, "Dr", ConsentStatus.Granted, Sample.Now);
        await repo.SetConsentAsync(_patient, _doctor, "Dr", ConsentStatus.Revoked, Sample.Now.AddMinutes(1));

        var only = Assert.Single(await repo.GetConsentsAsync(_patient));
        Assert.Equal((ConsentStatus.Revoked, Sample.Now.AddMinutes(1)), (only.Status, only.DecidedAt));
        Assert.Null(await repo.GetConsentAsync(_patient, NewId()));
    }

    [Fact]
    public async Task Simultaneous_first_decisions_leave_one_document()
    {
        var repo = new RecordAccessRepository(mongo.Context);
        await Task.WhenAll(Enumerable.Range(0, 10).Select(i =>
            repo.SetConsentAsync(_patient, _doctor, "Dr", i % 2 == 0 ? ConsentStatus.Granted : ConsentStatus.Revoked, Sample.Now)));
        Assert.Single(await repo.GetConsentsAsync(_patient));
    }

    [Fact]
    public async Task Log_is_newest_first_paged_and_only_about_this_patient_by_others()
    {
        var repo = new RecordAccessRepository(mongo.Context);
        for (var i = 0; i < 3; i++) await repo.AddLogAsync(Entry(Sample.Now.AddMinutes(i)));
        await repo.AddLogAsync(Entry(Sample.Now.AddMinutes(9), actor: _patient));   // own view
        await repo.AddLogAsync(Entry(Sample.Now.AddMinutes(9), patient: NewId()));

        Assert.Equal([2, 1], (await repo.GetLogAsync(_patient, 0, 2)).Select(l => (l.At - Sample.Now).TotalMinutes));
        Assert.Equal([0], (await repo.GetLogAsync(_patient, 2, 2)).Select(l => (l.At - Sample.Now).TotalMinutes));
    }

    [Fact]
    public async Task Emergency_is_found_only_for_the_same_doctor_and_after_the_given_time()
    {
        var repo = new RecordAccessRepository(mongo.Context);
        await repo.AddLogAsync(Entry(Sample.Now, RecordArea.EmergencyRequest));
        await repo.AddLogAsync(Entry(Sample.Now.AddMinutes(5)));   // an ordinary view is no emergency

        Assert.Equal(Sample.Now, (await repo.GetLatestEmergencyAsync(_patient, _doctor, Sample.Now.AddTicks(-10_000)))!.At);
        Assert.Null(await repo.GetLatestEmergencyAsync(_patient, _doctor, Sample.Now));
        Assert.Null(await repo.GetLatestEmergencyAsync(_patient, NewId(), Sample.Now.AddDays(-1)));
    }

    [Theory]
    [InlineData(AppointmentStatus.Booked), InlineData(AppointmentStatus.Confirmed), InlineData(AppointmentStatus.CheckedIn), InlineData(AppointmentStatus.InConsultation)]
    [InlineData(AppointmentStatus.Completed), InlineData(AppointmentStatus.Cancelled), InlineData(AppointmentStatus.NoShow)]
    public async Task Appointment_query_agrees_with_the_policy_for_every_status(AppointmentStatus status)
    {
        await mongo.Context.Appointments.InsertOneAsync(new Appointment
        {
            SlotId = NewId(), PatientId = _patient, DoctorId = _doctor, HospitalId = NewId(), BookedByUserId = _patient, ClinicDate = "2026-03-10", Status = status, IsActive = false
        }, cancellationToken: Ct);
        var repo = new AppointmentRepository(mongo.Context);
        Assert.Equal(MediTrack.Web.Services.ConsentRecordAccessPolicy.GivesAccess(status), await repo.HasWithDoctorAsync(_patient, _doctor));
        Assert.False(await repo.HasWithDoctorAsync(_patient, NewId()));
    }
}
