using MediTrack.Web.Models;
using MediTrack.Web.Services;
using NSubstitute;

namespace MediTrack.Tests.Services;

public class CreateEncounterAsyncTests : ServiceTestBase
{
    private Task<RecordResult<Encounter>> Create(EncounterInput input) =>
        Service.CreateEncounterAsync(Sample.Doctor, Sample.PatientId, input);

    [Fact]
    public async Task Saves_trimmed_input_with_author_and_time()
    {
        var e = (await Create(Sample.Visit())).Value!;
        Assert.Equal("J06.9", e.DiagnosisCode);
        Assert.Equal("Fever", e.ChiefComplaint);
        Assert.Equal("Since Monday", e.Notes);
        Assert.Equal("Common cold", e.DiagnosisDescription);
        Assert.Equal((Sample.PatientId, Sample.DoctorId, "Dr. One", Sample.Now), (e.PatientId, e.DoctorId, e.DoctorName, e.CreatedAt));
        Assert.Equal(DateTimeKind.Utc, e.VisitDate.Kind);
        await Encounters.Received(1).CreateAsync(e);
    }

    [Theory]
    [InlineData(Role.Patient), InlineData(Role.Receptionist), InlineData(Role.Pharmacist), InlineData(Role.Admin)]
    public async Task Only_doctors_can_create(Role role) =>
        AssertFail(RecordOutcome.AccessDenied, await Service.CreateEncounterAsync(Sample.ActorWith(role), Sample.PatientId, Sample.Visit()));

    [Fact]
    public async Task Unknown_patient_is_not_found() =>
        AssertFail(RecordOutcome.NotFound, await Service.CreateEncounterAsync(Sample.Doctor, Sample.UnknownId, Sample.Visit()));

    public static TheoryData<string> InvalidCases =>
        ["future", "too old", "no complaint", "no notes", "bad code", "no diagnosis", "systolic only", "diastolic only", "BP reversed", "BP equal"];

    [Theory]
    [MemberData(nameof(InvalidCases))]
    public async Task Invalid_input_is_rejected_and_not_saved(string problem)
    {
        var ok = Sample.Visit();
        var input = problem switch
        {
            "future" => ok with { VisitDateUtc = Sample.Now.AddDays(1) },
            "too old" => ok with { VisitDateUtc = new DateTime(1899, 12, 31) },
            "no complaint" => ok with { ChiefComplaint = " " },
            "no notes" => ok with { Notes = "" },
            "bad code" => ok with { DiagnosisCode = "XYZ" },
            "no diagnosis" => ok with { DiagnosisDescription = " " },
            "systolic only" => ok with { Vitals = new VitalSigns { SystolicBp = 120 } },
            "diastolic only" => ok with { Vitals = new VitalSigns { DiastolicBp = 80 } },
            "BP reversed" => ok with { Vitals = new VitalSigns { SystolicBp = 80, DiastolicBp = 120 } },
            _ => ok with { Vitals = new VitalSigns { SystolicBp = 90, DiastolicBp = 90 } }
        };
        AssertFail(RecordOutcome.Invalid, await Create(input));
        await Encounters.DidNotReceiveWithAnyArgs().CreateAsync(default!);
    }

    [Theory]
    [InlineData(5, true), InlineData(6, false)]
    public async Task Visit_time_may_be_up_to_five_minutes_ahead(int minutes, bool accepted) =>
        Assert.Equal(accepted, (await Create(Sample.Visit() with { VisitDateUtc = Sample.Now.AddMinutes(minutes) })).Succeeded);

    private static VitalSigns Vital(string name, double value) => name switch
    {
        "temperature" => new() { TemperatureC = value },
        "pulse" => new() { PulseBpm = (int)value },
        "systolic" => new() { SystolicBp = (int)value, DiastolicBp = 40 },
        "diastolic" => new() { SystolicBp = 200, DiastolicBp = (int)value },
        "respiratory" => new() { RespiratoryRate = (int)value },
        "spo2" => new() { SpO2 = (int)value },
        "weight" => new() { WeightKg = value },
        "height" => new() { HeightCm = value },
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };

    [Theory]
    [InlineData("temperature", 29.9, 45.1), InlineData("temperature", double.NaN, double.PositiveInfinity)]
    [InlineData("pulse", 19, 251), InlineData("systolic", 49, 261), InlineData("diastolic", 29, 161)]
    [InlineData("respiratory", 4, 61), InlineData("spo2", 49, 101), InlineData("weight", 0.4, 400.1), InlineData("height", 29.9, 250.1)]
    public async Task Vitals_outside_the_range_are_rejected(string name, double low, double high)
    {
        AssertFail(RecordOutcome.Invalid, await Create(Sample.Visit(Vital(name, low))));
        AssertFail(RecordOutcome.Invalid, await Create(Sample.Visit(Vital(name, high))));
    }

    [Theory]
    [InlineData("temperature", 30, 45), InlineData("pulse", 20, 250), InlineData("systolic", 50, 260), InlineData("diastolic", 30, 160)]
    [InlineData("respiratory", 5, 60), InlineData("spo2", 50, 100), InlineData("weight", 0.5, 400), InlineData("height", 30, 250)]
    public async Task Vitals_on_the_limits_are_accepted(string name, double low, double high)
    {
        Assert.True((await Create(Sample.Visit(Vital(name, low)))).Succeeded);
        Assert.True((await Create(Sample.Visit(Vital(name, high)))).Succeeded);
    }
}

public class UpdateEncounterAsyncTests : ServiceTestBase
{
    private Task<RecordResult<Encounter>> Update(RecordActor? actor = null, EncounterInput? input = null) =>
        Service.UpdateEncounterAsync(actor ?? Sample.Doctor, Sample.EncounterId, input ?? Sample.Visit());

    [Fact]
    public async Task Author_can_edit_and_database_gets_the_24_hour_cutoff()
    {
        StoreEncounter();
        var e = (await Update()).Value!;
        Assert.Equal("Fever", e.ChiefComplaint);
        Assert.Equal(Sample.Now, e.UpdatedAt);
        await Encounters.Received(1).UpdateClinicalFieldsAsync(e, Sample.DoctorId, Sample.Now.AddHours(-24));
    }

    [Fact]
    public async Task Another_doctor_cannot_edit()
    {
        StoreEncounter();
        AssertFail(RecordOutcome.NotTreatingDoctor, await Update(Sample.OtherDoctor));
    }

    [Fact]
    public async Task Patient_cannot_edit() => AssertFail(RecordOutcome.AccessDenied, await Update(Sample.Patient));

    [Fact]
    public async Task Unknown_visit_is_not_found() => AssertFail(RecordOutcome.NotFound, await Update());

    [Theory]
    [InlineData(86399, true), InlineData(86400, false), InlineData(86401, false)]
    public async Task Locks_exactly_24_hours_after_creation(int ageSeconds, bool editable)
    {
        StoreEncounter(Sample.Now.AddSeconds(-ageSeconds));
        Assert.Equal(editable ? RecordOutcome.Success : RecordOutcome.Locked, (await Update()).Outcome);
    }

    [Fact]
    public async Task Invalid_input_is_not_saved()
    {
        StoreEncounter();
        AssertFail(RecordOutcome.Invalid, await Update(input: Sample.Visit() with { DiagnosisCode = "bad" }));
        await Encounters.DidNotReceiveWithAnyArgs().UpdateClinicalFieldsAsync(default!, default!, default);
    }

    [Fact]
    public async Task Save_refused_by_the_database_is_reported_as_locked()
    {
        StoreEncounter();
        Encounters.UpdateClinicalFieldsAsync(default!, default!, default).ReturnsForAnyArgs(false);
        AssertFail(RecordOutcome.Locked, await Update());
    }
}

public class AddHistoryItemAsyncTests : ServiceTestBase
{
    private Task<RecordResult<MedicalHistoryItem>> Add(HistoryItemInput input) =>
        Service.AddHistoryItemAsync(Sample.Doctor, Sample.PatientId, input);

    [Fact]
    public async Task Saves_an_active_normalized_entry()
    {
        var item = (await Add(Sample.Allergy("  PeniCillin "))).Value!;
        Assert.Equal(("PeniCillin", "penicillin", HistoryItemStatus.Active), (item.Description, item.NormalizedDescription, item.Status));
        Assert.Equal((AllergySeverity.Severe, "Rash"), (item.Severity, item.Reaction));
        Assert.Equal((Sample.DoctorId, "Dr. One", Sample.Now), (item.RecordedByDoctorId, item.RecordedByName, item.CreatedAt));
        await History.Received(1).CreateAsync(item);
    }

    [Theory]
    [InlineData(HistoryItemType.ChronicCondition), InlineData(HistoryItemType.Surgery)]
    public async Task Severity_and_reaction_are_cleared_for_other_types(HistoryItemType type)
    {
        var item = (await Add(Sample.Allergy() with { Type = type })).Value!;
        Assert.Null(item.Severity);
        Assert.Null(item.Reaction);
    }

    [Theory]
    [InlineData(Role.Patient), InlineData(Role.Receptionist), InlineData(Role.Pharmacist), InlineData(Role.Admin)]
    public async Task Only_doctors_can_add(Role role) =>
        AssertFail(RecordOutcome.AccessDenied, await Service.AddHistoryItemAsync(Sample.ActorWith(role), Sample.PatientId, Sample.Allergy()));

    [Fact]
    public async Task Unknown_patient_is_not_found() =>
        AssertFail(RecordOutcome.NotFound, await Service.AddHistoryItemAsync(Sample.Doctor, Sample.UnknownId, Sample.Allergy()));

    [Fact]
    public async Task Allergy_needs_a_severity() => AssertFail(RecordOutcome.Invalid, await Add(Sample.Allergy() with { Severity = null }));

    [Fact]
    public async Task Description_is_required() => AssertFail(RecordOutcome.Invalid, await Add(Sample.Allergy("  ")));

    [Fact]
    public async Task Today_is_accepted_and_tomorrow_rejected()
    {
        Assert.True((await Add(Sample.Allergy() with { OnsetDateUtc = Sample.Now.Date })).Succeeded);
        AssertFail(RecordOutcome.Invalid, await Add(Sample.Allergy() with { OnsetDateUtc = Sample.Now.Date.AddDays(1) }));
    }

    [Fact]
    public async Task Today_follows_the_clinic_calendar_not_utc()
    {
        Clock.Now = new DateTime(2026, 3, 10, 20, 0, 0, DateTimeKind.Utc); // already 11 March, 02:00, in Dhaka
        Assert.True((await Add(Sample.Allergy() with { OnsetDateUtc = new DateTime(2026, 3, 11) })).Succeeded);
        AssertFail(RecordOutcome.Invalid, await Add(Sample.Allergy() with { OnsetDateUtc = new DateTime(2026, 3, 12) }));
    }

    [Fact]
    public async Task Active_duplicate_is_rejected()
    {
        History.ActiveDuplicateExistsAsync(Sample.PatientId, HistoryItemType.Allergy, "penicillin").Returns(true);
        AssertFail(RecordOutcome.Duplicate, await Add(Sample.Allergy("PENICILLIN")));
        await History.DidNotReceiveWithAnyArgs().CreateAsync(default!);
    }

    [Fact]
    public async Task Duplicate_caught_by_the_unique_index_is_reported()
    {
        History.CreateAsync(default!).ReturnsForAnyArgs(false);
        AssertFail(RecordOutcome.Duplicate, await Add(Sample.Allergy()));
    }
}

public class UpdateHistoryItemAsyncTests : ServiceTestBase
{
    private Task<RecordResult<MedicalHistoryItem>> Update(RecordActor? actor = null, HistoryItemInput? input = null) =>
        Service.UpdateHistoryItemAsync(actor ?? Sample.Doctor, Sample.ItemId, input ?? Sample.Allergy("Amoxicillin"));

    [Fact]
    public async Task Author_can_correct_an_entry()
    {
        StoreItem();
        var item = (await Update()).Value!;
        Assert.Equal("Amoxicillin", item.Description);
        Assert.Equal(Sample.Now, item.UpdatedAt);
        await History.Received(1).UpdateDetailsAsync(item, Sample.DoctorId, Sample.Now.AddHours(-24));
        await History.Received(1).ActiveDuplicateExistsAsync(Sample.PatientId, HistoryItemType.Allergy, "amoxicillin", Sample.ItemId);
    }

    [Fact]
    public async Task Type_never_changes()
    {
        StoreItem();
        Assert.Equal(HistoryItemType.Allergy, (await Update(input: Sample.Allergy() with { Type = HistoryItemType.Surgery })).Value!.Type);
    }

    [Fact]
    public async Task Another_doctor_cannot_edit()
    {
        StoreItem();
        AssertFail(RecordOutcome.NotTreatingDoctor, await Update(Sample.OtherDoctor));
    }

    [Fact]
    public async Task Patient_cannot_edit() => AssertFail(RecordOutcome.AccessDenied, await Update(Sample.Patient));

    [Fact]
    public async Task Unknown_entry_is_not_found() => AssertFail(RecordOutcome.NotFound, await Update());

    [Fact]
    public async Task Locked_after_24_hours()
    {
        StoreItem().CreatedAt = Sample.Now.AddHours(-24);
        AssertFail(RecordOutcome.Locked, await Update());
    }

    [Fact]
    public async Task Resolved_entry_is_locked()
    {
        StoreItem().Status = HistoryItemStatus.Resolved;
        AssertFail(RecordOutcome.Locked, await Update());
    }

    [Fact]
    public async Task Invalid_input_is_rejected()
    {
        StoreItem();
        AssertFail(RecordOutcome.Invalid, await Update(input: Sample.Allergy("")));
    }

    [Fact]
    public async Task Duplicate_of_another_entry_is_rejected()
    {
        StoreItem();
        History.ActiveDuplicateExistsAsync(default!, default, default!, default).ReturnsForAnyArgs(true);
        AssertFail(RecordOutcome.Duplicate, await Update());
    }

    [Fact]
    public async Task Save_refused_by_the_database_is_reported_as_locked()
    {
        StoreItem();
        History.UpdateDetailsAsync(default!, default!, default).ReturnsForAnyArgs(false);
        AssertFail(RecordOutcome.Locked, await Update());
    }
}

public class ResolveHistoryItemAsyncTests : ServiceTestBase
{
    [Fact]
    public async Task Any_doctor_can_resolve_even_after_24_hours()
    {
        StoreItem().CreatedAt = Sample.Now.AddYears(-1);
        var item = (await Service.ResolveHistoryItemAsync(Sample.OtherDoctor, Sample.ItemId)).Value!;
        Assert.Equal((HistoryItemStatus.Resolved, Sample.Now, "Dr. Two"), (item.Status, item.ResolvedAt, item.ResolvedByName));
        await History.Received(1).ResolveAsync(Sample.ItemId, "Dr. Two", Sample.Now);
    }

    [Fact]
    public async Task Patient_cannot_resolve() =>
        AssertFail(RecordOutcome.AccessDenied, await Service.ResolveHistoryItemAsync(Sample.Patient, Sample.ItemId));

    [Fact]
    public async Task Unknown_entry_is_not_found() =>
        AssertFail(RecordOutcome.NotFound, await Service.ResolveHistoryItemAsync(Sample.Doctor, Sample.ItemId));

    [Fact]
    public async Task Already_resolved_is_reported()
    {
        StoreItem().Status = HistoryItemStatus.Resolved;
        AssertFail(RecordOutcome.Locked, await Service.ResolveHistoryItemAsync(Sample.Doctor, Sample.ItemId));
    }

    [Fact]
    public async Task Resolved_by_someone_else_at_the_same_moment_is_reported()
    {
        StoreItem();
        History.ResolveAsync(default!, default!, default).ReturnsForAnyArgs(false);
        AssertFail(RecordOutcome.Locked, await Service.ResolveHistoryItemAsync(Sample.Doctor, Sample.ItemId));
    }
}

public class DescribeTests
{
    [Theory]
    [InlineData(HistoryItemType.Allergy, "allergy"), InlineData(HistoryItemType.ChronicCondition, "chronic condition")]
    [InlineData(HistoryItemType.Surgery, "surgery"), InlineData((HistoryItemType)99, "99")]
    public void Names_each_type(HistoryItemType type, string expected) => Assert.Equal(expected, HealthRecordService.Describe(type));
}

public class RecordResultTests
{
    [Fact]
    public void Ok_holds_the_value()
    {
        var r = RecordResult<int>.Ok(7);
        Assert.Equal((true, 7, null), (r.Succeeded, r.Value, r.Message));
    }

    [Fact]
    public void Fail_holds_outcome_and_message()
    {
        var r = RecordResult<string>.Fail(RecordOutcome.Locked, "no");
        Assert.Equal((false, RecordOutcome.Locked, "no", null), (r.Succeeded, r.Outcome, r.Message, r.Value));
    }
}

public class DefaultRecordAccessPolicyTests
{
    [Theory]
    [InlineData(Role.Doctor, Sample.UnknownId, true), InlineData(Role.Patient, Sample.PatientId, true), InlineData(Role.Patient, Sample.OtherPatientId, false)]
    [InlineData(Role.Receptionist, Sample.PatientId, false), InlineData(Role.Pharmacist, Sample.PatientId, false), InlineData(Role.Admin, Sample.PatientId, false)]
    public async Task CanViewAsync_follows_the_role(Role role, string actorId, bool allowed) =>
        Assert.Equal(allowed, await new DefaultRecordAccessPolicy().CanViewAsync(new RecordActor(actorId, "x", role), Sample.PatientId));
}
