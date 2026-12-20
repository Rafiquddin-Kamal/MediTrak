using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;

namespace MediTrack.Tests.Repositories;

[Collection("mongo")]
public class PatientProfileRepositoryTests(MongoFixture mongo)
{
    private static string NewId() => ObjectId.GenerateNewId().ToString();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Third_strike_within_30_days_applies_a_seven_day_booking_block()
    {
        var patientId = NewId();
        var now = DateTime.SpecifyKind(new DateTime(2026, 12, 20, 8, 0, 0), DateTimeKind.Utc);
        await mongo.Context.PatientProfiles.InsertOneAsync(new PatientProfile { Id = patientId }, cancellationToken: Ct);
        var repository = new PatientProfileRepository(mongo.Context);

        Assert.Null(await repository.RegisterBookingStrikeAsync(patientId, now));
        Assert.Null(await repository.RegisterBookingStrikeAsync(patientId, now.AddDays(1)));
        var blockedUntil = await repository.RegisterBookingStrikeAsync(patientId, now.AddDays(2));

        Assert.Equal(now.AddDays(9), blockedUntil);
        var saved = await repository.GetByUserIdAsync(patientId);
        Assert.Equal(3, saved!.BookingPolicyStrikes.Count);
        Assert.Equal(now.AddDays(9), saved.BlockedUntil);
    }

    [Fact]
    public async Task Strike_older_than_30_days_is_pruned_and_does_not_count()
    {
        var patientId = NewId();
        var now = DateTime.SpecifyKind(new DateTime(2026, 12, 20, 8, 0, 0), DateTimeKind.Utc);
        await mongo.Context.PatientProfiles.InsertOneAsync(new PatientProfile
        {
            Id = patientId,
            BookingPolicyStrikes = [now.AddDays(-31), now.AddDays(-29)]
        }, cancellationToken: Ct);
        var repository = new PatientProfileRepository(mongo.Context);

        var blockedUntil = await repository.RegisterBookingStrikeAsync(patientId, now);

        Assert.Null(blockedUntil);
        var saved = await repository.GetByUserIdAsync(patientId);
        Assert.Equal(2, saved!.BookingPolicyStrikes.Count);
        Assert.DoesNotContain(saved.BookingPolicyStrikes, strike => strike == now.AddDays(-31));
    }
}
