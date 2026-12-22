using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;

namespace MediTrack.Tests.Repositories;

// F4 queries against real MongoDB. The database is shared by the "mongo" collection, so every test uses new doctor
// ids and a unique specialty name: it cannot see documents written by other tests.

[Collection("mongo")]
public class DoctorSearchSlotQueryTests(MongoFixture mongo)
{
    private static string NewId() => ObjectId.GenerateNewId().ToString();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTime Now = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddHours(4), DateTimeKind.Utc);

    private async Task<Slot> Stored(string doctorId, DateTime startUtc, SlotStatus status = SlotStatus.Open, string? hospitalId = null)
    {
        var slot = new Slot
        {
            Id = NewId(), DoctorId = doctorId, HospitalId = hospitalId ?? NewId(), AvailabilityTemplateId = NewId(),
            StartUtc = startUtc, EndUtc = startUtc.AddMinutes(30), Status = status, CreatedAt = Now
        };
        await mongo.Context.Slots.InsertOneAsync(slot, cancellationToken: Ct);
        return slot;
    }

    [Fact]
    public async Task Returns_the_earliest_open_slot_of_each_doctor_inside_the_range()
    {
        var repo = new SlotRepository(mongo.Context);
        var (a, b, noOpen, notAsked) = (NewId(), NewId(), NewId(), NewId());
        await Stored(a, Now);                                    // starts exactly at "from": excluded
        await Stored(a, Now.AddMinutes(30), SlotStatus.Booked);  // earlier but not open
        await Stored(a, Now.AddMinutes(45), SlotStatus.Held);
        await Stored(a, Now.AddMinutes(50), SlotStatus.Blocked);
        await Stored(a, Now.AddHours(3));                        // inserted before the earlier one: order must come from $sort
        var aEarliest = await Stored(a, Now.AddHours(1));
        var bEarliest = await Stored(b, Now.AddDays(2));
        await Stored(b, Now.AddDays(14));                        // exactly at "to": excluded
        await Stored(noOpen, Now.AddHours(1), SlotStatus.Booked);
        await Stored(notAsked, Now.AddHours(1));

        var found = await repo.GetEarliestOpenPerDoctorAsync([a, b, noOpen], null, Now, Now.AddDays(14));

        Assert.Equal(new[] { aEarliest.Id, bEarliest.Id }.Order(), found.Select(s => s.Id).Order());
        Assert.Equivalent(aEarliest, found.Single(s => s.DoctorId == a));
    }

    [Fact]
    public async Task Hospital_filter_returns_the_earliest_slot_at_that_hospital_only()
    {
        var repo = new SlotRepository(mongo.Context);
        var (doctor, other, hospitalA, hospitalB) = (NewId(), NewId(), NewId(), NewId());
        await Stored(doctor, Now.AddHours(1), hospitalId: hospitalA);
        var atB = await Stored(doctor, Now.AddHours(5), hospitalId: hospitalB);
        await Stored(doctor, Now.AddHours(6), hospitalId: hospitalB);
        await Stored(other, Now.AddHours(1), hospitalId: hospitalA);

        var found = await repo.GetEarliestOpenPerDoctorAsync([doctor, other], hospitalB, Now, Now.AddDays(14));

        Assert.Equal(atB.Id, Assert.Single(found).Id);
    }

    [Fact]
    public async Task Doctor_with_no_slot_in_range_is_left_out()
    {
        var repo = new SlotRepository(mongo.Context);
        var doctor = NewId();
        await Stored(doctor, Now.AddDays(3));
        Assert.Empty(await repo.GetEarliestOpenPerDoctorAsync([doctor], null, Now, Now.AddDays(1)));
    }

    [Fact]
    public async Task Empty_doctor_list_returns_nothing() =>
        Assert.Empty(await new SlotRepository(mongo.Context).GetEarliestOpenPerDoctorAsync([], null, Now, Now.AddDays(14)));
}

[Collection("mongo")]
public class DoctorSearchProfileQueryTests(MongoFixture mongo)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<DoctorProfile> Stored(string specialty, decimal fee,
        DoctorVerificationStatus status = DoctorVerificationStatus.Approved)
    {
        var profile = new DoctorProfile
        {
            Id = ObjectId.GenerateNewId().ToString(), Specialty = specialty, ConsultationFee = fee,
            LicenceNumber = "L-" + Guid.NewGuid().ToString("N"), VerificationStatus = status, CreatedAt = DateTime.UtcNow
        };
        await mongo.Context.DoctorProfiles.InsertOneAsync(profile, cancellationToken: Ct);
        return profile;
    }

    private static string UniqueSpecialty() => "Spec" + Guid.NewGuid().ToString("N")[..10];

    [Fact]
    public async Task SearchApprovedAsync_matches_specialty_ignoring_case_and_returns_only_approved()
    {
        var repo = new DoctorProfileRepository(mongo.Context);
        var specialty = UniqueSpecialty();
        var approved = await Stored(specialty, 1000m);
        await Stored(specialty, 1000m, DoctorVerificationStatus.Pending);
        await Stored(specialty, 1000m, DoctorVerificationStatus.Rejected);
        await Stored(specialty, 1000m, DoctorVerificationStatus.Suspended);
        await Stored(specialty + "x", 1000m);                     // a longer name is not the same specialty

        var found = await repo.SearchApprovedAsync("  " + specialty.ToUpperInvariant() + " ", null);

        Assert.Equal([approved.Id], found.Select(p => p.Id));
    }

    [Fact]
    public async Task SearchApprovedAsync_includes_a_fee_equal_to_the_maximum_and_excludes_higher()
    {
        var repo = new DoctorProfileRepository(mongo.Context);
        var specialty = UniqueSpecialty();
        var cheaper = await Stored(specialty, 999.50m);
        var equal = await Stored(specialty, 1000m);
        await Stored(specialty, 1000.01m);

        var found = await repo.SearchApprovedAsync(specialty, 1000m);

        Assert.Equal(new[] { cheaper.Id, equal.Id }.Order(), found.Select(p => p.Id).Order());
    }

    [Fact]
    public async Task SearchApprovedAsync_without_filters_returns_approved_doctors_of_every_specialty()
    {
        var repo = new DoctorProfileRepository(mongo.Context);
        var one = await Stored(UniqueSpecialty(), 500m);
        var two = await Stored(UniqueSpecialty(), 5000m);
        var pending = await Stored(UniqueSpecialty(), 500m, DoctorVerificationStatus.Pending);

        var ids = (await repo.SearchApprovedAsync(null, null)).Select(p => p.Id).ToList();

        Assert.Contains(one.Id, ids);
        Assert.Contains(two.Id, ids);
        Assert.DoesNotContain(pending.Id, ids);
    }

    [Fact]
    public async Task GetApprovedSpecialtiesAsync_lists_specialties_of_approved_doctors_only()
    {
        var repo = new DoctorProfileRepository(mongo.Context);
        var approved = UniqueSpecialty();
        var pendingOnly = UniqueSpecialty();
        await Stored(approved, 1000m);
        await Stored(approved, 1200m);
        await Stored(pendingOnly, 1000m, DoctorVerificationStatus.Pending);

        var specialties = await repo.GetApprovedSpecialtiesAsync();

        Assert.Single(specialties, s => s == approved);
        Assert.DoesNotContain(pendingOnly, specialties);
    }
}
