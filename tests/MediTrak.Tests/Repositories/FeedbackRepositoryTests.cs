using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace MediTrack.Tests.Repositories;

/// <summary>F13 against real MongoDB: one review per visit, and an average that always matches the visible reviews.</summary>
[Collection("mongo")]
public class FeedbackRepositoryTests(MongoFixture mongo)
{
    private static string NewId() => ObjectId.GenerateNewId().ToString();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Feedback Review(string doctorId, int rating, string? appointmentId = null, int minutes = 0) => new()
    {
        Id = NewId(), AppointmentId = appointmentId ?? NewId(), PatientId = NewId(), PatientName = "Pat", DoctorId = doctorId, DoctorName = "Dr",
        Rating = rating, CreatedAt = Sample.Now.AddMinutes(minutes)
    };

    private async Task<(FeedbackRepository Repo, string DoctorId)> Doctor()
    {
        var repo = new FeedbackRepository(mongo.RequireTransactions());
        var id = NewId();
        await mongo.Context.DoctorProfiles.InsertOneAsync(new DoctorProfile { Id = id, Specialty = "X", LicenceNumber = "L-" + id, CreatedAt = Sample.Now }, cancellationToken: Ct);
        return (repo, id);
    }

    private async Task<(double, int)> Rating(string doctorId)
    {
        var p = await mongo.Context.DoctorProfiles.Find(d => d.Id == doctorId).SingleAsync(Ct);
        return (p.RatingAverage, p.RatingCount);
    }

    [Fact]
    public async Task The_average_follows_adding_hiding_and_restoring()
    {
        var (repo, doctor) = await Doctor();
        var (five, two) = (Review(doctor, 5), Review(doctor, 2, minutes: 1));
        Assert.Equal(FeedbackWriteResult.Saved, await repo.AddAsync(five));
        Assert.Equal((5d, 1), await Rating(doctor));
        await repo.AddAsync(two);
        await repo.AddAsync(Review(NewId(), 1));   // another doctor
        Assert.Equal((3.5, 2), await Rating(doctor));
        Assert.Equal([two.Id, five.Id], (await repo.GetVisibleForDoctorAsync(doctor, 0, 10)).Select(f => f.Id));

        Assert.Equal(FeedbackWriteResult.Saved, await repo.HideAsync(two, "Abusive", NewId(), "Admin", Sample.Now));
        Assert.Equal(FeedbackWriteResult.Conflict, await repo.HideAsync(two, "Again", NewId(), "Admin", Sample.Now));
        Assert.Equal((5d, 1), await Rating(doctor));
        Assert.Equal(five.Id, Assert.Single(await repo.GetVisibleForDoctorAsync(doctor, 0, 10)).Id);
        Assert.Contains(await repo.GetForModerationAsync(true, 0, 100), f => f.Id == two.Id && f.HiddenReason == "Abusive");

        await repo.HideAsync(five, "Last one", NewId(), "Admin", Sample.Now);
        Assert.Equal((0d, 0), await Rating(doctor));   // unrated again

        Assert.Equal(FeedbackWriteResult.Saved, await repo.RestoreAsync(two, NewId(), "Admin", Sample.Now));
        Assert.Equal(FeedbackWriteResult.Conflict, await repo.RestoreAsync(two, NewId(), "Admin", Sample.Now));
        Assert.Equal((2d, 1), await Rating(doctor));
    }

    [Fact]
    public async Task Of_simultaneous_reviews_of_one_visit_one_is_saved()
    {
        var (repo, doctor) = await Doctor();
        var visit = NewId();
        var results = await Task.WhenAll(new[] { 1, 3, 5 }.Select(r => repo.AddAsync(Review(doctor, r, visit))));
        Assert.Single(results, r => r == FeedbackWriteResult.Saved);
        Assert.Equal(2, results.Count(r => r == FeedbackWriteResult.Conflict));
        Assert.Equal(((double)(await repo.GetByAppointmentAsync(visit))!.Rating, 1), await Rating(doctor));
    }

    [Fact]
    public async Task Simultaneous_reviews_of_one_doctor_are_all_counted()
    {
        var (repo, doctor) = await Doctor();
        int[] ratings = [1, 2, 3, 4, 5, 5, 4, 5];
        var results = await Task.WhenAll(ratings.Select(r => repo.AddAsync(Review(doctor, r))));
        Assert.All(results, r => Assert.Equal(FeedbackWriteResult.Saved, r));
        Assert.Equal((ratings.Average(), ratings.Length), await Rating(doctor));
    }
}
