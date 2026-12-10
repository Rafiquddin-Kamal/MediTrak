using MediTrack.Web.Models;
using MediTrack.Web.Services;
using NSubstitute;

namespace MediTrack.Tests.Services;

public class SearchPatientsAsyncTests : ServiceTestBase
{
    [Fact]
    public async Task Doctor_gets_matching_patients()
    {
        Users.SearchByRoleAsync(Role.Patient, "pat", 25).Returns([Sample.PatientUser()]);
        var result = await Service.SearchPatientsAsync(Sample.Doctor, "pat");
        Assert.Equal(Sample.PatientId, Assert.Single(result.Value!).Id);
    }

    [Theory]
    [InlineData(Role.Patient), InlineData(Role.Receptionist), InlineData(Role.Pharmacist), InlineData(Role.Admin)]
    public async Task Other_roles_are_denied(Role role)
    {
        AssertFail(RecordOutcome.AccessDenied, await Service.SearchPatientsAsync(Sample.ActorWith(role), "pat"));
        await Users.DidNotReceiveWithAnyArgs().SearchByRoleAsync(default, default, default);
    }
}

public class GetPatientAsyncTests : ServiceTestBase
{
    [Fact]
    public async Task Doctor_can_open_any_patient() =>
        Assert.Equal(Sample.PatientId, (await Service.GetPatientAsync(Sample.Doctor, Sample.PatientId)).Value!.Id);

    [Fact]
    public async Task Patient_can_open_own_record() =>
        Assert.True((await Service.GetPatientAsync(Sample.Patient, Sample.PatientId)).Succeeded);

    [Fact]
    public async Task Patient_cannot_open_another_patient() =>
        AssertFail(RecordOutcome.AccessDenied, await Service.GetPatientAsync(Sample.Patient, Sample.OtherPatientId));

    [Theory]
    [InlineData(null), InlineData(""), InlineData("not-an-id"), InlineData(Sample.UnknownId)]
    public async Task Bad_or_unknown_id_is_not_found(string? id) =>
        AssertFail(RecordOutcome.NotFound, await Service.GetPatientAsync(Sample.Doctor, id!));

    [Fact]
    public async Task User_who_is_not_a_patient_is_not_found()
    {
        Users.GetByIdAsync(Sample.OtherDoctorId).Returns(new User { Id = Sample.OtherDoctorId, Role = Role.Doctor });
        AssertFail(RecordOutcome.NotFound, await Service.GetPatientAsync(Sample.Doctor, Sample.OtherDoctorId));
    }
}

public class GetRecordAsyncTests : ServiceTestBase
{
    [Fact]
    public async Task Banner_holds_only_active_allergies_most_severe_first()
    {
        var mild = Sample.Item(description: "Dust"); mild.Severity = AllergySeverity.Mild;
        var severe = Sample.Item(description: "Penicillin");
        var resolved = Sample.Item(description: "Egg"); resolved.Status = HistoryItemStatus.Resolved;
        History.GetByPatientAsync(Sample.PatientId).Returns([mild, resolved, Sample.Item(HistoryItemType.Surgery, "Appendectomy"), severe]);

        var record = (await Service.GetRecordAsync(Sample.Doctor, Sample.PatientId)).Value!;

        Assert.Equal(["Penicillin", "Dust"], record.ActiveAllergies.Select(a => a.Description));
        Assert.Equal(4, record.History.Count);
    }

    [Fact]
    public async Task Timeline_merges_visits_and_history_newest_first()
    {
        var surgery = Sample.Item(HistoryItemType.Surgery, "Appendectomy");
        surgery.OnsetDate = new DateTime(2010, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var allergy = Sample.Item();
        allergy.Status = HistoryItemStatus.Resolved;
        History.GetByPatientAsync(Sample.PatientId).Returns([surgery, allergy]);
        Encounters.GetByPatientAsync(Sample.PatientId).Returns([Sample.Encounter()]);

        var timeline = (await Service.GetRecordAsync(Sample.Doctor, Sample.PatientId)).Value!.Timeline;

        Assert.Equal([TimelineKind.Allergy, TimelineKind.Visit, TimelineKind.Surgery], timeline.Select(t => t.Kind));
        Assert.Equal("Penicillin (Severe allergy)", timeline[0].Title);
        Assert.True(timeline[0].IsResolved);
        Assert.Equal("Visit: URTI (J06.9)", timeline[1].Title);
        Assert.Equal(Sample.EncounterId, timeline[1].EncounterId);
    }

    [Fact]
    public async Task Denied_access_reads_no_clinical_data()
    {
        AssertFail(RecordOutcome.AccessDenied, await Service.GetRecordAsync(Sample.Patient, Sample.OtherPatientId));
        await Encounters.DidNotReceiveWithAnyArgs().GetByPatientAsync(default!);
        await History.DidNotReceiveWithAnyArgs().GetByPatientAsync(default!);
    }
}

public class GetEncounterAsyncTests : ServiceTestBase
{
    [Fact]
    public async Task Doctor_and_owner_can_read()
    {
        StoreEncounter();
        Assert.True((await Service.GetEncounterAsync(Sample.OtherDoctor, Sample.EncounterId)).Succeeded);
        Assert.True((await Service.GetEncounterAsync(Sample.Patient, Sample.EncounterId)).Succeeded);
    }

    [Fact]
    public async Task Another_patient_is_denied()
    {
        StoreEncounter();
        AssertFail(RecordOutcome.AccessDenied, await Service.GetEncounterAsync(new RecordActor(Sample.OtherPatientId, "P", Role.Patient), Sample.EncounterId));
    }

    [Theory]
    [InlineData("bad"), InlineData(Sample.UnknownId)]
    public async Task Bad_or_unknown_id_is_not_found(string id) =>
        AssertFail(RecordOutcome.NotFound, await Service.GetEncounterAsync(Sample.Doctor, id));
}

public class GetHistoryItemAsyncTests : ServiceTestBase
{
    [Fact]
    public async Task Doctor_and_owner_can_read()
    {
        StoreItem();
        Assert.True((await Service.GetHistoryItemAsync(Sample.OtherDoctor, Sample.ItemId)).Succeeded);
        Assert.True((await Service.GetHistoryItemAsync(Sample.Patient, Sample.ItemId)).Succeeded);
    }

    [Fact]
    public async Task Admin_is_denied()
    {
        StoreItem();
        AssertFail(RecordOutcome.AccessDenied, await Service.GetHistoryItemAsync(Sample.ActorWith(Role.Admin), Sample.ItemId));
    }

    [Theory]
    [InlineData("bad"), InlineData(Sample.UnknownId)]
    public async Task Bad_or_unknown_id_is_not_found(string id) =>
        AssertFail(RecordOutcome.NotFound, await Service.GetHistoryItemAsync(Sample.Doctor, id));
}

public class GetActiveAllergiesAsyncTests : ServiceTestBase
{
    [Fact]
    public async Task Returns_the_stored_allergies()
    {
        History.GetActiveAllergiesAsync(Sample.PatientId).Returns([Sample.Item()]);
        Assert.Single(await Service.GetActiveAllergiesAsync(Sample.PatientId));
    }

    [Fact]
    public async Task Bad_id_returns_empty_without_querying()
    {
        Assert.Empty(await Service.GetActiveAllergiesAsync("bad"));
        await History.DidNotReceiveWithAnyArgs().GetActiveAllergiesAsync(default!);
    }
}
