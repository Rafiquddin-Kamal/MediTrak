using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;

namespace MediTrack.Web.Services;

/// <summary>A review as doctors and patients see it: without the patient's name.</summary>
public sealed record PublicReview(int Rating, string? Comment, DateTime CreatedAt);
public sealed record DoctorReviews(string DoctorId, string DoctorName, double Average, int Count, IReadOnlyList<PublicReview> Reviews, int Page, bool HasMore);
public sealed record ModerationPage(IReadOnlyList<Feedback> Reviews, bool Hidden, int Page, bool HasMore);

/// <summary>F13 – Patient Feedback &amp; Ratings.</summary>
public interface IFeedbackService
{
    /// <summary>The visit the patient is about to review.</summary>
    Task<RecordResult<Appointment>> GetForReviewAsync(RecordActor actor, string? appointmentId);
    Task<RecordResult<Feedback>> SubmitAsync(RecordActor actor, string? appointmentId, int rating, string? comment);

    /// <summary>The patient's own ratings by appointment id; empty for anyone else.</summary>
    Task<IReadOnlyDictionary<string, int>> GetMyRatingsAsync(RecordActor actor);
    Task<RecordResult<DoctorReviews>> GetForDoctorAsync(string? doctorId, int page);

    Task<RecordResult<ModerationPage>> GetForModerationAsync(RecordActor actor, bool hidden, int page);
    Task<RecordResult<Feedback>> HideAsync(RecordActor actor, string? feedbackId, string? reason);
    Task<RecordResult<Feedback>> RestoreAsync(RecordActor actor, string? feedbackId);
}

/// <summary>
/// F13 business rules:
///  - only the patient of a Completed appointment reviews it, once: 1 to 5 stars and an optional comment. A review cannot be edited;
///  - a review counts and is visible straight away. An admin can hide it with a written reason, and restore it;
///  - hidden reviews do not count. The doctor's average and count are recalculated together with every change;
///  - doctors and other patients never see who wrote a review; admins do.
/// </summary>
public sealed class FeedbackService : IFeedbackService
{
    public const int MinRating = 1;
    public const int MaxRating = 5;
    public const int MaxCommentLength = 1000;
    public const int MinReasonLength = 5;
    public const int MaxReasonLength = 300;
    public const int PageSize = 20;
    private const int MaxPage = 10_000;

    private readonly IFeedbackRepository _feedback;
    private readonly IAppointmentRepository _appointments;
    private readonly IUserRepository _users;
    private readonly IDoctorProfileRepository _doctors;
    private readonly INotificationService _notifications;
    private readonly ClinicTime _clinicTime;
    private readonly TimeProvider _time;
    private readonly ILogger<FeedbackService> _logger;

    public FeedbackService(IFeedbackRepository feedback, IAppointmentRepository appointments, IUserRepository users, IDoctorProfileRepository doctors,
        INotificationService notifications, ClinicTime clinicTime, TimeProvider time, ILogger<FeedbackService> logger)
    {
        _feedback = feedback;
        _appointments = appointments;
        _users = users;
        _doctors = doctors;
        _notifications = notifications;
        _clinicTime = clinicTime;
        _time = time;
        _logger = logger;
    }

    private DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    // ---------------------------------------------------------------- patient

    public async Task<RecordResult<Appointment>> GetForReviewAsync(RecordActor actor, string? appointmentId)
    {
        if (actor.Role != Role.Patient) return Fail<Appointment>(RecordOutcome.AccessDenied, "Only patients can review a visit.");
        var appointment = IsObjectId(appointmentId) ? await _appointments.GetByIdAsync(appointmentId!) : null;
        if (appointment is null) return Fail<Appointment>(RecordOutcome.NotFound, "Appointment not found.");
        if (appointment.PatientId != actor.Id) return Fail<Appointment>(RecordOutcome.AccessDenied, "You can only review your own visits.");
        if (appointment.Status != AppointmentStatus.Completed) return Fail<Appointment>(RecordOutcome.Locked, "You can review a visit after it is completed.");
        return await _feedback.GetByAppointmentAsync(appointmentId!) is null
            ? RecordResult<Appointment>.Ok(appointment)
            : Fail<Appointment>(RecordOutcome.Duplicate, AlreadyReviewed);
    }

    public async Task<RecordResult<Feedback>> SubmitAsync(RecordActor actor, string? appointmentId, int rating, string? comment)
    {
        var visit = await GetForReviewAsync(actor, appointmentId);
        if (!visit.Succeeded) return Fail<Feedback>(visit.Outcome, visit.Message!);
        if (rating is < MinRating or > MaxRating) return Fail<Feedback>(RecordOutcome.Invalid, $"Choose {MinRating} to {MaxRating} stars.");
        var text = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        if (text?.Length > MaxCommentLength) return Fail<Feedback>(RecordOutcome.Invalid, $"The comment can have at most {MaxCommentLength} characters.");

        var appointment = visit.Value!;
        var feedback = new Feedback
        {
            Id = ObjectId.GenerateNewId().ToString(), AppointmentId = appointment.Id!, PatientId = actor.Id, PatientName = appointment.PatientName,
            DoctorId = appointment.DoctorId, DoctorName = appointment.DoctorName, Rating = rating, Comment = text, CreatedAt = UtcNow
        };
        var written = await _feedback.AddAsync(feedback);
        if (written != FeedbackWriteResult.Saved) return NotSaved(written, RecordOutcome.Duplicate, AlreadyReviewed);

        await TryNotifyAsync(feedback.DoctorId, "New patient review", $"A patient gave you {Stars(rating)}.", "/Feedback");
        return RecordResult<Feedback>.Ok(feedback);
    }

    public async Task<IReadOnlyDictionary<string, int>> GetMyRatingsAsync(RecordActor actor) =>
        actor.Role != Role.Patient
            ? new Dictionary<string, int>()
            : (await _feedback.GetForPatientAsync(actor.Id)).ToDictionary(f => f.AppointmentId, f => f.Rating);

    // ---------------------------------------------------------------- everyone who is signed in

    public async Task<RecordResult<DoctorReviews>> GetForDoctorAsync(string? doctorId, int page)
    {
        var user = IsObjectId(doctorId) ? await _users.GetByIdAsync(doctorId!) : null;
        var profile = user?.Role == Role.Doctor ? await _doctors.GetByUserIdAsync(doctorId!) : null;
        if (user is null || profile is null) return Fail<DoctorReviews>(RecordOutcome.NotFound, "Doctor not found.");

        page = Math.Clamp(page, 1, MaxPage);
        var reviews = await _feedback.GetVisibleForDoctorAsync(doctorId!, (page - 1) * PageSize, PageSize + 1);   // one extra: is there a next page?
        return RecordResult<DoctorReviews>.Ok(new DoctorReviews(doctorId!, user.Name, profile.RatingAverage, profile.RatingCount,
            reviews.Take(PageSize).Select(f => new PublicReview(f.Rating, f.Comment, f.CreatedAt)).ToList(), page, reviews.Count > PageSize));
    }

    // ---------------------------------------------------------------- admin

    public async Task<RecordResult<ModerationPage>> GetForModerationAsync(RecordActor actor, bool hidden, int page)
    {
        if (actor.Role != Role.Admin) return Fail<ModerationPage>(RecordOutcome.AccessDenied, AdminOnly);
        page = Math.Clamp(page, 1, MaxPage);
        var reviews = await _feedback.GetForModerationAsync(hidden, (page - 1) * PageSize, PageSize + 1);
        return RecordResult<ModerationPage>.Ok(new ModerationPage(reviews.Take(PageSize).ToList(), hidden, page, reviews.Count > PageSize));
    }

    public async Task<RecordResult<Feedback>> HideAsync(RecordActor actor, string? feedbackId, string? reason)
    {
        var found = await FindForAdminAsync(actor, feedbackId);
        if (!found.Succeeded) return found;
        var text = reason?.Trim() ?? string.Empty;
        if (text.Length is < MinReasonLength or > MaxReasonLength)
            return Fail<Feedback>(RecordOutcome.Invalid, $"Give a reason of {MinReasonLength} to {MaxReasonLength} characters.");

        var feedback = found.Value!;
        var written = await _feedback.HideAsync(feedback, text, actor.Id, actor.Name, UtcNow);
        if (written != FeedbackWriteResult.Saved) return NotSaved(written, RecordOutcome.Invalid, "This review is already hidden.");
        await TryNotifyAsync(feedback.PatientId, "Your review was hidden",
            $"An administrator hid your review of {feedback.DoctorName} from {_clinicTime.FormatDate(feedback.CreatedAt)}. Reason: {text}", "/Appointment/Mine");
        return found;
    }

    public async Task<RecordResult<Feedback>> RestoreAsync(RecordActor actor, string? feedbackId)
    {
        var found = await FindForAdminAsync(actor, feedbackId);
        if (!found.Succeeded) return found;
        var feedback = found.Value!;
        var written = await _feedback.RestoreAsync(feedback, actor.Id, actor.Name, UtcNow);
        if (written != FeedbackWriteResult.Saved) return NotSaved(written, RecordOutcome.Invalid, "This review is already visible.");
        await TryNotifyAsync(feedback.PatientId, "Your review is visible again", $"An administrator restored your review of {feedback.DoctorName}.", "/Appointment/Mine");
        return found;
    }

    // ---------------------------------------------------------------- helpers

    private const string AlreadyReviewed = "You have already reviewed this visit.";
    private const string AdminOnly = "Only administrators can moderate reviews.";

    private async Task<RecordResult<Feedback>> FindForAdminAsync(RecordActor actor, string? feedbackId)
    {
        if (actor.Role != Role.Admin) return Fail<Feedback>(RecordOutcome.AccessDenied, AdminOnly);
        var feedback = IsObjectId(feedbackId) ? await _feedback.GetByIdAsync(feedbackId!) : null;
        return feedback is null ? Fail<Feedback>(RecordOutcome.NotFound, "Review not found.") : RecordResult<Feedback>.Ok(feedback);
    }

    private static RecordResult<Feedback> NotSaved(FeedbackWriteResult written, RecordOutcome conflict, string message) =>
        written == FeedbackWriteResult.TransactionsUnsupported
            ? Fail<Feedback>(RecordOutcome.Invalid, "Reviews need MongoDB transactions, which require a replica set (see README section 2).")
            : Fail<Feedback>(conflict, message);

    private async Task TryNotifyAsync(string recipientId, string title, string message, string actionUrl)
    {
        try { await _notifications.SendAsync(recipientId, NotificationCategory.System, title, message, actionUrl); }
        catch (Exception ex) { _logger.LogWarning(ex, "Review notification {Title} could not be sent.", title); }
    }

    private static string Stars(int rating) => rating == 1 ? "1 star" : $"{rating} stars";
    private static bool IsObjectId(string? id) => ObjectId.TryParse(id, out _);
    private static RecordResult<T> Fail<T>(RecordOutcome outcome, string message) => RecordResult<T>.Fail(outcome, message);
}
