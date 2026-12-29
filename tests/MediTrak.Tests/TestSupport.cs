using System.Security.Claims;
using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using NSubstitute;

namespace MediTrack.Tests;

/// <summary>A clock the test controls, so the 24-hour rule can be checked to the second.</summary>
public sealed class FixedClock(DateTime utcNow) : TimeProvider
{
    public DateTime Now { get; set; } = utcNow;
    public override DateTimeOffset GetUtcNow() => new(Now, TimeSpan.Zero);
}

/// <summary>Ids, actors and sample data shared by the tests.</summary>
public static class Sample
{
    public const string PatientId = "64b000000000000000000001";
    public const string OtherPatientId = "64b000000000000000000002";
    public const string DoctorId = "64b000000000000000000011";
    public const string OtherDoctorId = "64b000000000000000000012";
    public const string EncounterId = "64b0000000000000000000e1";
    public const string ItemId = "64b0000000000000000000a1";
    public const string UnknownId = "64b0000000000000000000ff";

    /// <summary>16:00 on 10 March in Dhaka (UTC+6).</summary>
    public static readonly DateTime Now = new(2026, 3, 10, 10, 0, 0, DateTimeKind.Utc);

    public static readonly RecordActor Doctor = new(DoctorId, "Dr. One", Role.Doctor);
    public static readonly RecordActor OtherDoctor = new(OtherDoctorId, "Dr. Two", Role.Doctor);
    public static readonly RecordActor Patient = new(PatientId, "Pat One", Role.Patient);
    public static RecordActor ActorWith(Role role) => new(UnknownId, "Someone", role);

    public static User PatientUser(string id = PatientId) =>
        new() { Id = id, Name = "Pat One", Email = "pat@test.local", Role = Role.Patient };

    public static Encounter Encounter(DateTime? createdAt = null) => new()
    {
        Id = EncounterId, PatientId = PatientId, DoctorId = DoctorId, DoctorName = "Dr. One",
        VisitDate = Now.AddHours(-2), ChiefComplaint = "Cough", Notes = "Dry cough", DiagnosisCode = "J06.9",
        DiagnosisDescription = "URTI", CreatedAt = createdAt ?? Now.AddHours(-1)
    };

    public static MedicalHistoryItem Item(HistoryItemType type = HistoryItemType.Allergy, string description = "Penicillin") => new()
    {
        Id = ItemId, PatientId = PatientId, Type = type, Description = description,
        NormalizedDescription = MedicalHistoryItem.Normalize(description),
        Severity = type == HistoryItemType.Allergy ? AllergySeverity.Severe : null,
        RecordedByDoctorId = DoctorId, RecordedByName = "Dr. One", CreatedAt = Now.AddHours(-1)
    };

    public static EncounterInput Visit(VitalSigns? vitals = null) =>
        new(Now.AddHours(-1), " Fever ", " Since Monday ", vitals ?? new VitalSigns(), " j06.9 ", " Common cold ");

    public static HistoryItemInput Allergy(string description = "Penicillin") =>
        new(HistoryItemType.Allergy, description, AllergySeverity.Severe, "Rash", null, null);

    public static ClaimsPrincipal Principal(RecordActor actor) => new(new ClaimsIdentity(
    [
        new Claim(ClaimTypes.NameIdentifier, actor.Id),
        new Claim(ClaimTypes.Name, actor.Name),
        new Claim(ClaimTypes.Role, actor.Role.ToString())
    ], "test"));
}

/// <summary>Any doctor, or the patient. For tests of other rules; F12's real policy has its own tests.</summary>
public sealed class RoleOnlyAccessPolicy : IRecordAccessPolicy
{
    public Task<bool> CanViewAsync(RecordActor actor, string patientId, RecordArea area) =>
        Task.FromResult(actor.Role == Role.Doctor || (actor.Role == Role.Patient && actor.Id == patientId));
}

/// <summary>The real HealthRecordService and a simple access policy, with substitute repositories and a fixed clock.</summary>
public abstract class ServiceTestBase
{
    protected readonly IUserRepository Users = Substitute.For<IUserRepository>();
    protected readonly IEncounterRepository Encounters = Substitute.For<IEncounterRepository>();
    protected readonly IMedicalHistoryRepository History = Substitute.For<IMedicalHistoryRepository>();
    protected readonly FixedClock Clock = new(Sample.Now);
    protected readonly HealthRecordService Service;

    protected ServiceTestBase()
    {
        Service = new HealthRecordService(Users, Encounters, History, new RoleOnlyAccessPolicy(), Clock, new ClinicTime("Asia/Dhaka"));
        Users.GetByIdAsync(Sample.PatientId).Returns(Sample.PatientUser());
        Users.GetByIdAsync(Sample.OtherPatientId).Returns(Sample.PatientUser(Sample.OtherPatientId));
        Encounters.GetByPatientAsync(Arg.Any<string>()).Returns([]);
        History.GetByPatientAsync(Arg.Any<string>()).Returns([]);
        Encounters.UpdateClinicalFieldsAsync(default!, default!, default).ReturnsForAnyArgs(true);
        History.CreateAsync(default!).ReturnsForAnyArgs(true);
        History.UpdateDetailsAsync(default!, default!, default).ReturnsForAnyArgs(true);
        History.ResolveAsync(default!, default!, default).ReturnsForAnyArgs(true);
    }

    protected Encounter StoreEncounter(DateTime? createdAt = null)
    {
        var e = Sample.Encounter(createdAt);
        Encounters.GetByIdAsync(e.Id!).Returns(e);
        return e;
    }

    protected MedicalHistoryItem StoreItem(HistoryItemType type = HistoryItemType.Allergy)
    {
        var item = Sample.Item(type);
        History.GetByIdAsync(item.Id!).Returns(item);
        return item;
    }

    protected static void AssertFail<T>(RecordOutcome expected, RecordResult<T> result)
    {
        Assert.Equal(expected, result.Outcome);
        Assert.False(result.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
    }
}
