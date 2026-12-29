using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MediTrack.Tests.Services;

/// <summary>F13 – who may review and moderate, with substitute repositories.</summary>
public class FeedbackServiceTests
{
    private const string VisitId = "64b0000000000000000000d1";
    private const string FeedbackId = "64b0000000000000000000f1";
    private static readonly RecordActor Admin = Sample.ActorWith(Role.Admin);

    private readonly IFeedbackRepository _feedback = Substitute.For<IFeedbackRepository>();
    private readonly IAppointmentRepository _appointments = Substitute.For<IAppointmentRepository>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IDoctorProfileRepository _doctors = Substitute.For<IDoctorProfileRepository>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly Appointment _visit = new()
    {
        Id = VisitId, PatientId = Sample.PatientId, PatientName = "Pat One", DoctorId = Sample.DoctorId, DoctorName = "Dr. One",
        StartUtc = Sample.Now.AddDays(-1), Status = AppointmentStatus.Completed
    };
    private readonly Feedback _stored = new()
    {
        Id = FeedbackId, AppointmentId = VisitId, PatientId = Sample.PatientId, PatientName = "Pat One", DoctorId = Sample.DoctorId, DoctorName = "Dr. One",
        Rating = 2, Comment = "Slow", CreatedAt = Sample.Now
    };
    private readonly FeedbackService _service;

    public FeedbackServiceTests()
    {
        _service = new FeedbackService(_feedback, _appointments, _users, _doctors, _notifications, new ClinicTime("Asia/Dhaka"), new FixedClock(Sample.Now),
            NullLogger<FeedbackService>.Instance);
        _appointments.GetByIdAsync(VisitId).Returns(_visit);
        _feedback.GetByAppointmentAsync(default!).ReturnsForAnyArgs((Feedback?)null);
        _feedback.GetByIdAsync(FeedbackId).Returns(_stored);
        _feedback.GetByIdAsync(Sample.UnknownId).Returns((Feedback?)null);
        _feedback.AddAsync(default!).ReturnsForAnyArgs(FeedbackWriteResult.Saved);
        _feedback.HideAsync(default!, default!, default!, default!, default).ReturnsForAnyArgs(FeedbackWriteResult.Saved);
        _feedback.RestoreAsync(default!, default!, default!, default).ReturnsForAnyArgs(FeedbackWriteResult.Saved);
        _users.GetByIdAsync(Sample.DoctorId).Returns(new User { Id = Sample.DoctorId, Name = "Dr. One", Role = Role.Doctor });
        _users.GetByIdAsync(Sample.PatientId).Returns(Sample.PatientUser());
        _doctors.GetByUserIdAsync(Sample.DoctorId).Returns(new DoctorProfile { Id = Sample.DoctorId, RatingAverage = 4.5, RatingCount = 2 });
    }

    private Task<RecordResult<Feedback>> Submit(int rating = 5, string? comment = null, RecordActor? actor = null, string? visit = VisitId) =>
        _service.SubmitAsync(actor ?? Sample.Patient, visit, rating, comment);

    // ------------------------------------------------------------------ submitting

    [Fact]
    public async Task The_patient_reviews_a_completed_visit()
    {
        Assert.True((await Submit(4, "  Kind and clear ")).Succeeded);
        await _feedback.Received(1).AddAsync(Arg.Is<Feedback>(f => f.AppointmentId == VisitId && f.PatientId == Sample.PatientId && f.DoctorId == Sample.DoctorId &&
            f.Rating == 4 && f.Comment == "Kind and clear" && !f.IsHidden && f.CreatedAt == Sample.Now));
        // The doctor is told, but not by whom.
        await _notifications.Received(1).SendAsync(Sample.DoctorId, NotificationCategory.System, Arg.Any<string>(),
            Arg.Is<string>(m => m.Contains("4 stars") && !m.Contains("Pat One")), "/Feedback");
    }

    [Theory]
    [InlineData(AppointmentStatus.Booked), InlineData(AppointmentStatus.Confirmed), InlineData(AppointmentStatus.CheckedIn)]
    [InlineData(AppointmentStatus.InConsultation), InlineData(AppointmentStatus.Cancelled), InlineData(AppointmentStatus.NoShow)]
    public async Task Only_a_completed_visit_can_be_reviewed(AppointmentStatus status)
    {
        _visit.Status = status;
        Assert.Equal(RecordOutcome.Locked, (await Submit()).Outcome);
        await _feedback.DidNotReceiveWithAnyArgs().AddAsync(default!);
    }

    [Fact]
    public async Task Nobody_reviews_someone_elses_visit()
    {
        Assert.Equal(RecordOutcome.AccessDenied, (await Submit(actor: new RecordActor(Sample.OtherPatientId, "Other", Role.Patient))).Outcome);
        foreach (var role in new[] { Role.Doctor, Role.Receptionist, Role.Pharmacist, Role.Admin })
            Assert.Equal(RecordOutcome.AccessDenied, (await Submit(actor: new RecordActor(Sample.PatientId, "x", role))).Outcome);
        Assert.Equal(RecordOutcome.NotFound, (await Submit(visit: "bad")).Outcome);
        Assert.Equal(RecordOutcome.NotFound, (await Submit(visit: null)).Outcome);
        await _feedback.DidNotReceiveWithAnyArgs().AddAsync(default!);
    }

    [Theory]
    [InlineData(0, 0, false), InlineData(1, 0, true), InlineData(5, 1000, true), InlineData(6, 0, false), InlineData(-1, 0, false), InlineData(5, 1001, false)]
    public async Task Stars_and_comment_length_are_checked(int rating, int length, bool ok) =>
        Assert.Equal(ok ? RecordOutcome.Success : RecordOutcome.Invalid, (await Submit(rating, new string('x', length))).Outcome);

    [Fact]
    public async Task A_second_review_is_refused_also_when_both_are_sent_together()
    {
        _feedback.AddAsync(default!).ReturnsForAnyArgs(FeedbackWriteResult.Conflict);
        Assert.Equal(RecordOutcome.Duplicate, (await Submit()).Outcome);
        _feedback.GetByAppointmentAsync(VisitId).Returns(_stored);
        Assert.Equal(RecordOutcome.Duplicate, (await _service.GetForReviewAsync(Sample.Patient, VisitId)).Outcome);
        await _notifications.DidNotReceiveWithAnyArgs().SendAsync(default!, default, default!, default!, default);
    }

    [Fact]
    public async Task A_missing_replica_set_is_explained_and_a_failed_notification_ignored()
    {
        _feedback.AddAsync(default!).ReturnsForAnyArgs(FeedbackWriteResult.TransactionsUnsupported);
        Assert.Contains("replica set", (await Submit()).Message);
        _feedback.AddAsync(default!).ReturnsForAnyArgs(FeedbackWriteResult.Saved);
        _notifications.SendAsync(default!, default, default!, default!, default).ThrowsAsyncForAnyArgs(new TimeoutException());
        Assert.True((await Submit()).Succeeded);
    }

    // ------------------------------------------------------------------ reading

    [Fact]
    public async Task A_doctors_page_has_the_average_and_paging()
    {
        _feedback.GetVisibleForDoctorAsync(Sample.DoctorId, FeedbackService.PageSize, FeedbackService.PageSize + 1)
            .Returns(Enumerable.Repeat(_stored, FeedbackService.PageSize + 1).ToList());
        var page = (await _service.GetForDoctorAsync(Sample.DoctorId, 2)).Value!;
        Assert.Equal((4.5, 2, 2, true, FeedbackService.PageSize), (page.Average, page.Count, page.Page, page.HasMore, page.Reviews.Count));
        Assert.Equal(new PublicReview(2, "Slow", Sample.Now), page.Reviews[0]);
    }

    [Theory]
    [InlineData(Sample.PatientId), InlineData(Sample.UnknownId), InlineData("bad"), InlineData(null)]
    public async Task Only_doctors_have_a_review_page(string? id) =>
        Assert.Equal(RecordOutcome.NotFound, (await _service.GetForDoctorAsync(id, 1)).Outcome);

    [Fact]
    public async Task My_ratings_are_only_for_patients()
    {
        _feedback.GetForPatientAsync(Sample.PatientId).Returns([_stored]);
        Assert.Equal(2, (await _service.GetMyRatingsAsync(Sample.Patient))[VisitId]);
        Assert.Empty(await _service.GetMyRatingsAsync(new RecordActor(Sample.PatientId, "x", Role.Receptionist)));
    }

    // ------------------------------------------------------------------ moderation

    [Theory]
    [InlineData(Role.Patient), InlineData(Role.Doctor), InlineData(Role.Receptionist), InlineData(Role.Pharmacist)]
    public async Task Only_admins_moderate(Role role)
    {
        var actor = Sample.ActorWith(role);
        Assert.Equal(RecordOutcome.AccessDenied, (await _service.GetForModerationAsync(actor, false, 1)).Outcome);
        Assert.Equal(RecordOutcome.AccessDenied, (await _service.HideAsync(actor, FeedbackId, "Abusive words")).Outcome);
        Assert.Equal(RecordOutcome.AccessDenied, (await _service.RestoreAsync(actor, FeedbackId)).Outcome);
        await _feedback.DidNotReceiveWithAnyArgs().HideAsync(default!, default!, default!, default!, default);
    }

    [Theory]
    [InlineData(4, false), InlineData(5, true), InlineData(300, true), InlineData(301, false)]
    public async Task Hiding_needs_a_reason(int length, bool ok) => Assert.Equal(ok ? RecordOutcome.Success : RecordOutcome.Invalid,
        (await _service.HideAsync(Admin, FeedbackId, $" {new string('x', length)} ")).Outcome);

    [Fact]
    public async Task The_patient_is_told_about_hiding_and_restoring()
    {
        Assert.True((await _service.HideAsync(Admin, FeedbackId, "Abusive words")).Succeeded);
        await _feedback.Received(1).HideAsync(_stored, "Abusive words", Admin.Id, Admin.Name, Sample.Now);
        await _notifications.Received(1).SendAsync(Sample.PatientId, NotificationCategory.System, "Your review was hidden", Arg.Is<string>(m => m.Contains("Abusive words")), Arg.Any<string>());
        Assert.True((await _service.RestoreAsync(Admin, FeedbackId)).Succeeded);
        await _notifications.Received(2).SendAsync(Sample.PatientId, NotificationCategory.System, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>());
    }

    [Fact]
    public async Task Moderating_twice_or_an_unknown_review_is_reported()
    {
        _feedback.HideAsync(default!, default!, default!, default!, default).ReturnsForAnyArgs(FeedbackWriteResult.Conflict);
        Assert.Equal(RecordOutcome.Invalid, (await _service.HideAsync(Admin, FeedbackId, "Abusive words")).Outcome);
        Assert.Equal(RecordOutcome.NotFound, (await _service.HideAsync(Admin, Sample.UnknownId, "Abusive words")).Outcome);
        Assert.Equal(RecordOutcome.NotFound, (await _service.RestoreAsync(Admin, "bad")).Outcome);
        await _notifications.DidNotReceiveWithAnyArgs().SendAsync(default!, default, default!, default!, default);
    }
}
