using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;

namespace MediTrack.Web.Services;

public sealed record LabVisit(Encounter Encounter, string PatientName, IReadOnlyList<LabOrder> Orders);
public sealed record LabPatient(string PatientId, string PatientName, IReadOnlyList<LabOrder> Orders);

/// <summary>F9 – Lab Test Ordering &amp; Result Review.</summary>
public interface ILabService
{
    /// <summary>All tests and outside reports of one patient: the patient, or a doctor with access (F12).</summary>
    Task<RecordResult<LabPatient>> GetForPatientAsync(RecordActor actor, string patientId);
    Task<RecordResult<LabVisit>> GetForVisitAsync(RecordActor actor, string encounterId);
    Task<RecordResult<LabOrder>> GetAsync(RecordActor actor, string orderId);
    Task<RecordResult<CheckedReport>> GetFileAsync(RecordActor actor, string orderId);

    Task<RecordResult<LabOrder>> OrderAsync(RecordActor actor, string encounterId, string? testName, string? instructions);

    Task<RecordResult<IReadOnlyList<LabOrder>>> GetWorklistAsync(RecordActor actor);
    Task<RecordResult<LabOrder>> CollectAsync(RecordActor actor, string orderId);
    /// <summary>The order a receptionist is about to upload the result for.</summary>
    Task<RecordResult<LabOrder>> GetForUploadAsync(RecordActor actor, string orderId);
    Task<RecordResult<LabOrder>> UploadResultAsync(RecordActor actor, string orderId, ReportUpload? upload);

    /// <summary>The active doctors who have access to this patient's record.</summary>
    Task<RecordResult<IReadOnlyList<DoctorChoice>>> GetReviewersAsync(RecordActor actor);
    Task<RecordResult<LabOrder>> UploadOutsideAsync(RecordActor actor, string? doctorId, string? title, ReportUpload? upload);

    Task<RecordResult<IReadOnlyList<LabOrder>>> GetToReviewAsync(RecordActor actor);
    Task<RecordResult<LabOrder>> ReviewAsync(RecordActor actor, string orderId, string? comment);
}

/// <summary>
/// F9 business rules:
///  - Ordered → Sample collected → Result uploaded → Reviewed, one step at a time; the database refuses a skipped or repeated step;
///  - only the treating doctor of a visit orders tests for it, and each test once per visit;
///  - receptionists collect samples and upload results. They see the worklist, but never a result;
///  - patients upload outside reports for a doctor who has access to their record; these go straight to review;
///  - only the doctor who ordered the test, or was chosen by the patient, reviews it;
///  - every doctor's or patient's view of a result is decided and logged by IRecordAccessPolicy (F12), as is reviewing;
///  - files must pass ReportFileRules. Patients can open a result before it is reviewed; the page says so.
/// </summary>
public sealed class LabService : ILabService
{
    public const int MaxTestNameLength = 100;
    public const int MaxInstructionsLength = 300;
    public const int MaxCommentLength = 1000;
    public const int ListLimit = 200;

    private readonly ILabOrderRepository _orders;
    private readonly IReportFileStore _files;
    private readonly IEncounterRepository _encounters;
    private readonly IUserRepository _users;
    private readonly IRecordAccessPolicy _access;
    private readonly IRecordAccessService _consents;
    private readonly INotificationService _notifications;
    private readonly TimeProvider _time;
    private readonly ILogger<LabService> _logger;

    public LabService(ILabOrderRepository orders, IReportFileStore files, IEncounterRepository encounters, IUserRepository users,
        IRecordAccessPolicy access, IRecordAccessService consents, INotificationService notifications, TimeProvider time, ILogger<LabService> logger)
    {
        _orders = orders;
        _files = files;
        _encounters = encounters;
        _users = users;
        _access = access;
        _consents = consents;
        _notifications = notifications;
        _time = time;
        _logger = logger;
    }

    private DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    // ---------------------------------------------------------------- reading

    public async Task<RecordResult<LabPatient>> GetForPatientAsync(RecordActor actor, string patientId)
    {
        var patient = IsObjectId(patientId) ? await _users.GetByIdAsync(patientId) : null;
        if (patient is null || patient.Role != Role.Patient) return Fail<LabPatient>(RecordOutcome.NotFound, "Patient not found.");
        return await _access.CanViewAsync(actor, patientId, RecordArea.LabReport)
            ? RecordResult<LabPatient>.Ok(new LabPatient(patientId, patient.Name, await _orders.GetForPatientAsync(patientId)))
            : Fail<LabPatient>(RecordOutcome.AccessDenied, NoAccess);
    }

    public async Task<RecordResult<LabVisit>> GetForVisitAsync(RecordActor actor, string encounterId)
    {
        var encounter = IsObjectId(encounterId) ? await _encounters.GetByIdAsync(encounterId) : null;
        if (encounter is null) return Fail<LabVisit>(RecordOutcome.NotFound, "Visit record not found.");
        if (!await _access.CanViewAsync(actor, encounter.PatientId, RecordArea.LabReport)) return Fail<LabVisit>(RecordOutcome.AccessDenied, NoAccess);
        var patient = await _users.GetByIdAsync(encounter.PatientId);
        return RecordResult<LabVisit>.Ok(new LabVisit(encounter, patient?.Name ?? "Patient", await _orders.GetForVisitAsync(encounterId)));
    }

    public async Task<RecordResult<LabOrder>> GetAsync(RecordActor actor, string orderId)
    {
        var order = await FindAsync(orderId);
        if (order is null) return Fail<LabOrder>(RecordOutcome.NotFound, NotFound);
        return await _access.CanViewAsync(actor, order.PatientId, RecordArea.LabReport)
            ? RecordResult<LabOrder>.Ok(order)
            : Fail<LabOrder>(RecordOutcome.AccessDenied, NoAccess);
    }

    public async Task<RecordResult<CheckedReport>> GetFileAsync(RecordActor actor, string orderId)
    {
        var order = await GetAsync(actor, orderId);
        if (!order.Succeeded) return Fail<CheckedReport>(order.Outcome, order.Message!);
        if (order.Value!.File is not { } file) return Fail<CheckedReport>(RecordOutcome.NotFound, "The result has not been uploaded yet.");
        var content = await _files.ReadAsync(file.FileId);
        return content is null
            ? Fail<CheckedReport>(RecordOutcome.NotFound, "The file is missing. Ask the clinic to check it.")
            : RecordResult<CheckedReport>.Ok(new CheckedReport(file.Name, file.ContentType, content));
    }

    // ---------------------------------------------------------------- ordering

    public async Task<RecordResult<LabOrder>> OrderAsync(RecordActor actor, string encounterId, string? testName, string? instructions)
    {
        if (actor.Role != Role.Doctor) return Fail<LabOrder>(RecordOutcome.AccessDenied, "Only doctors can order lab tests.");
        var encounter = IsObjectId(encounterId) ? await _encounters.GetByIdAsync(encounterId) : null;
        if (encounter is null) return Fail<LabOrder>(RecordOutcome.NotFound, "Visit record not found.");
        if (encounter.DoctorId != actor.Id)
            return Fail<LabOrder>(RecordOutcome.AccessDenied, $"Only {encounter.DoctorName}, the treating doctor, can order tests for this visit.");
        if (!await _access.CanViewAsync(actor, encounter.PatientId, RecordArea.LabReport)) return Fail<LabOrder>(RecordOutcome.AccessDenied, NoAccess);

        var name = LabOrder.CleanName(testName);
        if (name.Length is 0 or > MaxTestNameLength) return Fail<LabOrder>(RecordOutcome.Invalid, $"Enter the test name (at most {MaxTestNameLength} characters).");
        var note = Clean(instructions);
        if (note?.Length > MaxInstructionsLength) return Fail<LabOrder>(RecordOutcome.Invalid, $"Instructions can have at most {MaxInstructionsLength} characters.");

        var patient = await _users.GetByIdAsync(encounter.PatientId);
        var order = new LabOrder
        {
            Id = ObjectId.GenerateNewId().ToString(), Source = LabSource.Ordered, Status = LabStatus.Ordered,
            PatientId = encounter.PatientId, PatientName = patient?.Name ?? "Patient", DoctorId = actor.Id, DoctorName = encounter.DoctorName,
            EncounterId = encounterId, TestName = name, TestKey = name.ToLowerInvariant(), Instructions = note, CreatedAt = UtcNow
        };
        if (!await _orders.AddAsync(order)) return Fail<LabOrder>(RecordOutcome.Duplicate, $"{name} is already ordered for this visit.");

        await TryNotifyAsync(order.PatientId, "Lab test ordered", $"{order.DoctorName} ordered a lab test for you: {name}. Go to the reception desk to give the sample.", order);
        return RecordResult<LabOrder>.Ok(order);
    }

    // ---------------------------------------------------------------- reception

    public async Task<RecordResult<IReadOnlyList<LabOrder>>> GetWorklistAsync(RecordActor actor) =>
        actor.Role != Role.Receptionist
            ? Fail<IReadOnlyList<LabOrder>>(RecordOutcome.AccessDenied, ReceptionOnly)
            : RecordResult<IReadOnlyList<LabOrder>>.Ok(await _orders.GetWorklistAsync(ListLimit));

    public async Task<RecordResult<LabOrder>> CollectAsync(RecordActor actor, string orderId)
    {
        if (actor.Role != Role.Receptionist) return Fail<LabOrder>(RecordOutcome.AccessDenied, ReceptionOnly);
        var order = await FindAsync(orderId);
        if (order is null) return Fail<LabOrder>(RecordOutcome.NotFound, NotFound);
        return await _orders.TryCollectAsync(orderId, actor.Id, actor.Name, UtcNow)
            ? RecordResult<LabOrder>.Ok(order)
            : Fail<LabOrder>(RecordOutcome.Invalid, "The sample of this test was already collected.");
    }

    public async Task<RecordResult<LabOrder>> GetForUploadAsync(RecordActor actor, string orderId)
    {
        if (actor.Role != Role.Receptionist) return Fail<LabOrder>(RecordOutcome.AccessDenied, ReceptionOnly);
        var order = await FindAsync(orderId);
        if (order is null) return Fail<LabOrder>(RecordOutcome.NotFound, NotFound);
        return order.Status switch
        {
            LabStatus.SampleCollected => RecordResult<LabOrder>.Ok(order),
            LabStatus.Ordered => Fail<LabOrder>(RecordOutcome.Invalid, "Collect the sample before uploading a result."),
            _ => Fail<LabOrder>(RecordOutcome.Invalid, ResultExists)
        };
    }

    public async Task<RecordResult<LabOrder>> UploadResultAsync(RecordActor actor, string orderId, ReportUpload? upload)
    {
        var found = await GetForUploadAsync(actor, orderId);
        if (!found.Succeeded) return found;
        var order = found.Value!;
        var report = await ReportFileRules.CheckAsync(upload);
        if (!report.Succeeded) return Fail<LabOrder>(report.Outcome, report.Message!);

        var file = await StoreAsync(actor, report.Value!);
        if (!await KeepFileIfAsync(file, () => _orders.TryAttachResultAsync(orderId, file))) return Fail<LabOrder>(RecordOutcome.Invalid, ResultExists);

        (order.Status, order.File) = (LabStatus.ResultUploaded, file);
        await TryNotifyAsync(order.DoctorId, "Lab result to review", $"A lab result of {order.PatientName} is ready for your review.", order);
        await TryNotifyAsync(order.PatientId, "Lab result available", $"The result of your test {order.TestName} is available. {order.DoctorName} has not reviewed it yet.", order);
        return RecordResult<LabOrder>.Ok(order);
    }

    // ---------------------------------------------------------------- outside reports

    public async Task<RecordResult<IReadOnlyList<DoctorChoice>>> GetReviewersAsync(RecordActor actor)
    {
        if (actor.Role != Role.Patient) return Fail<IReadOnlyList<DoctorChoice>>(RecordOutcome.AccessDenied, "Only patients can upload outside reports.");
        var overview = await _consents.GetOverviewAsync(actor, 1);
        if (!overview.Succeeded) return Fail<IReadOnlyList<DoctorChoice>>(overview.Outcome, overview.Message!);
        var allowed = overview.Value!.Doctors.Where(d => d.Basis != AccessBasis.None).ToList();
        var active = (await _users.GetByIdsAsync(allowed.Select(d => d.DoctorId))).Where(u => u.IsActive && u.Role == Role.Doctor).Select(u => u.Id).ToHashSet();
        return RecordResult<IReadOnlyList<DoctorChoice>>.Ok(allowed.Where(d => active.Contains(d.DoctorId)).Select(d => new DoctorChoice(d.DoctorId, d.DoctorName)).ToList());
    }

    public async Task<RecordResult<LabOrder>> UploadOutsideAsync(RecordActor actor, string? doctorId, string? title, ReportUpload? upload)
    {
        var reviewers = await GetReviewersAsync(actor);
        if (!reviewers.Succeeded) return Fail<LabOrder>(reviewers.Outcome, reviewers.Message!);
        var doctor = reviewers.Value!.FirstOrDefault(d => d.Id == doctorId);
        if (doctor is null) return Fail<LabOrder>(RecordOutcome.Invalid, "Choose a doctor who has access to your record.");
        var name = LabOrder.CleanName(title);
        if (name.Length is 0 or > MaxTestNameLength) return Fail<LabOrder>(RecordOutcome.Invalid, $"Enter what the report is about (at most {MaxTestNameLength} characters).");
        var report = await ReportFileRules.CheckAsync(upload);
        if (!report.Succeeded) return Fail<LabOrder>(report.Outcome, report.Message!);

        var file = await StoreAsync(actor, report.Value!);
        var order = new LabOrder
        {
            Id = ObjectId.GenerateNewId().ToString(), Source = LabSource.Outside, Status = LabStatus.ResultUploaded,
            PatientId = actor.Id, PatientName = actor.Name, DoctorId = doctor.Id, DoctorName = doctor.Name,
            TestName = name, TestKey = name.ToLowerInvariant(), File = file, CreatedAt = file.UploadedAt
        };
        if (!await KeepFileIfAsync(file, () => _orders.AddAsync(order))) return Fail<LabOrder>(RecordOutcome.Invalid, "The report could not be saved. Try again.");

        await TryNotifyAsync(doctor.Id, "Outside report to review", $"{actor.Name} uploaded a report from outside the clinic for your review.", order);
        return RecordResult<LabOrder>.Ok(order);
    }

    // ---------------------------------------------------------------- review

    public async Task<RecordResult<IReadOnlyList<LabOrder>>> GetToReviewAsync(RecordActor actor) =>
        actor.Role != Role.Doctor
            ? Fail<IReadOnlyList<LabOrder>>(RecordOutcome.AccessDenied, "Only doctors review results.")
            : RecordResult<IReadOnlyList<LabOrder>>.Ok(await _orders.GetToReviewAsync(actor.Id, ListLimit));

    public async Task<RecordResult<LabOrder>> ReviewAsync(RecordActor actor, string orderId, string? comment)
    {
        if (actor.Role != Role.Doctor) return Fail<LabOrder>(RecordOutcome.AccessDenied, "Only doctors review results.");
        var found = await GetAsync(actor, orderId);   // F12: also refused after the patient removed access
        if (!found.Succeeded) return found;
        var order = found.Value!;
        if (order.DoctorId != actor.Id) return Fail<LabOrder>(RecordOutcome.NotTreatingDoctor, $"Only {order.DoctorName} can review this result.");
        if (order.Status < LabStatus.ResultUploaded) return Fail<LabOrder>(RecordOutcome.Invalid, "There is no result to review yet.");
        var text = Clean(comment);
        if (text?.Length > MaxCommentLength) return Fail<LabOrder>(RecordOutcome.Invalid, $"The comment can have at most {MaxCommentLength} characters.");
        if (!await _orders.TryReviewAsync(orderId, actor.Id, text, UtcNow)) return Fail<LabOrder>(RecordOutcome.Invalid, "This result was already reviewed.");

        await TryNotifyAsync(order.PatientId, "Lab result reviewed", $"{order.DoctorName} reviewed {order.TestName}{(text is null ? "" : " and left a comment")}.", order);
        return RecordResult<LabOrder>.Ok(order);
    }

    // ---------------------------------------------------------------- helpers

    private const string NoAccess = "You do not have access to this patient's lab results.";
    private const string NotFound = "Lab test not found.";
    private const string ReceptionOnly = "Only receptionists handle samples and result files.";
    private const string ResultExists = "A result was already uploaded for this test.";

    private async Task<LabOrder?> FindAsync(string orderId) => IsObjectId(orderId) ? await _orders.GetByIdAsync(orderId) : null;

    private async Task<ReportFile> StoreAsync(RecordActor actor, CheckedReport report) => new()
    {
        FileId = await _files.SaveAsync(report.Name, report.Content), Name = report.Name, ContentType = report.ContentType,
        Size = report.Content.Length, UploadedAt = UtcNow, UploadedByUserId = actor.Id, UploadedByName = actor.Name
    };

    /// <summary>The file is stored first. If the order is then not saved, the file is removed again.</summary>
    private async Task<bool> KeepFileIfAsync(ReportFile file, Func<Task<bool>> save)
    {
        var saved = false;
        try { return saved = await save(); }
        finally
        {
            if (!saved)
                try { await _files.DeleteAsync(file.FileId); }
                catch (Exception ex) { _logger.LogWarning(ex, "Unused lab report file {FileId} could not be removed.", file.FileId); }
        }
    }

    private async Task TryNotifyAsync(string recipientId, string title, string message, LabOrder order)
    {
        try { await _notifications.SendAsync(recipientId, NotificationCategory.MedicalRecord, title, message, $"/Lab/Details/{order.Id}"); }
        catch (Exception ex) { _logger.LogWarning(ex, "Notification {Title} failed for lab order {OrderId}.", title, order.Id); }
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    private static bool IsObjectId(string? id) => ObjectId.TryParse(id, out _);
    private static RecordResult<T> Fail<T>(RecordOutcome outcome, string message) => RecordResult<T>.Fail(outcome, message);
}
