using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MediTrack.Tests.Services;

/// <summary>F9 – who may take which step, with substitute repositories.</summary>
public class LabServiceTests
{
    private const string OrderId = "64b0000000000000000000d1";
    private const string FileId = "64b0000000000000000000f1";
    private static readonly RecordActor Reception = Sample.ActorWith(Role.Receptionist);

    private readonly ILabOrderRepository _orders = Substitute.For<ILabOrderRepository>();
    private readonly IReportFileStore _files = Substitute.For<IReportFileStore>();
    private readonly IEncounterRepository _encounters = Substitute.For<IEncounterRepository>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IRecordAccessPolicy _access = Substitute.For<IRecordAccessPolicy>();
    private readonly IRecordAccessService _consents = Substitute.For<IRecordAccessService>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly LabService _service;
    private LabOrder? _added;

    public LabServiceTests()
    {
        _service = new LabService(_orders, _files, _encounters, _users, _access, _consents, _notifications, new FixedClock(Sample.Now), NullLogger<LabService>.Instance);
        _users.GetByIdAsync(Sample.PatientId).Returns(Sample.PatientUser());
        _users.GetByIdsAsync(default!).ReturnsForAnyArgs(
        [
            new User { Id = Sample.DoctorId, Name = "Dr. One", Role = Role.Doctor, IsActive = true },
            new User { Id = Sample.UnknownId, Name = "Dr. Gone", Role = Role.Doctor, IsActive = false }
        ]);
        _encounters.GetByIdAsync(Sample.EncounterId).Returns(Sample.Encounter());
        _access.CanViewAsync(default!, default!, default).ReturnsForAnyArgs(true);
        _orders.AddAsync(Arg.Do<LabOrder>(o => _added = o)).Returns(true);
        _orders.TryCollectAsync(default!, default!, default!, default).ReturnsForAnyArgs(true);
        _orders.TryAttachResultAsync(default!, default!).ReturnsForAnyArgs(true);
        _orders.TryReviewAsync(default!, default!, default, default).ReturnsForAnyArgs(true);
        _files.SaveAsync(default!, default!).ReturnsForAnyArgs(FileId);
        _consents.GetOverviewAsync(default!, default).ReturnsForAnyArgs(RecordResult<AccessOverview>.Ok(new AccessOverview(
        [
            new DoctorAccess(Sample.DoctorId, "Dr. One", AccessBasis.Appointment, null),
            new DoctorAccess(Sample.OtherDoctorId, "Dr. Two", AccessBasis.None, Sample.Now),
            new DoctorAccess(Sample.UnknownId, "Dr. Gone", AccessBasis.Consent, Sample.Now)
        ], [], [], 1, false)));
    }

    private LabOrder Stored(LabStatus status)
    {
        var order = new LabOrder
        {
            Id = OrderId, Status = status, PatientId = Sample.PatientId, PatientName = "Pat One", DoctorId = Sample.DoctorId, DoctorName = "Dr. One",
            TestName = "CBC", File = status >= LabStatus.ResultUploaded ? new ReportFile { FileId = FileId, Name = "cbc.pdf", ContentType = "application/pdf" } : null
        };
        _orders.GetByIdAsync(OrderId).Returns(order);
        return order;
    }

    private static ReportUpload Pdf() => new("cbc.pdf", ReportFileRulesTests.Pdf.Length, new MemoryStream(ReportFileRulesTests.Pdf));

    private void NoAccess() => _access.CanViewAsync(default!, default!, default).ReturnsForAnyArgs(false);

    private Task Told(string userId, int times = 1) => _notifications.Received(times).SendAsync(userId, NotificationCategory.MedicalRecord,
        Arg.Any<string>(), Arg.Any<string>(), Arg.Is<string>(u => u.StartsWith("/Lab/Details/")));

    // ------------------------------------------------------------------ ordering

    [Fact]
    public async Task The_treating_doctor_orders_a_test()
    {
        var result = await _service.OrderAsync(Sample.Doctor, Sample.EncounterId, "  Complete   Blood count ", " Fasting ");
        Assert.True(result.Succeeded, result.Message);
        Assert.Equal((LabSource.Ordered, LabStatus.Ordered, "Complete Blood count", "complete blood count", "Fasting", Sample.PatientId, Sample.DoctorId, Sample.EncounterId, Sample.Now),
            (_added!.Source, _added.Status, _added.TestName, _added.TestKey, _added.Instructions, _added.PatientId, _added.DoctorId, _added.EncounterId, _added.CreatedAt));
        await Told(Sample.PatientId);
    }

    [Fact]
    public async Task Nobody_else_orders_for_that_visit()
    {
        foreach (var actor in new[] { Sample.OtherDoctor, Sample.Patient, Reception, Sample.ActorWith(Role.Admin) })
            Assert.Equal(RecordOutcome.AccessDenied, (await _service.OrderAsync(actor, Sample.EncounterId, "CBC", null)).Outcome);
        Assert.Equal(RecordOutcome.NotFound, (await _service.OrderAsync(Sample.Doctor, "bad", "CBC", null)).Outcome);
        NoAccess();   // the patient removed the doctor's access
        Assert.Equal(RecordOutcome.AccessDenied, (await _service.OrderAsync(Sample.Doctor, Sample.EncounterId, "CBC", null)).Outcome);
        await _orders.DidNotReceiveWithAnyArgs().AddAsync(default!);
    }

    [Theory]
    [InlineData(0, 0, false), InlineData(1, 0, true), InlineData(100, 300, true), InlineData(101, 0, false), InlineData(5, 301, false)]
    public async Task Text_lengths_are_checked(int name, int instructions, bool ok) => Assert.Equal(ok ? RecordOutcome.Success : RecordOutcome.Invalid,
        (await _service.OrderAsync(Sample.Doctor, Sample.EncounterId, new string('x', name), new string('y', instructions))).Outcome);

    [Fact]
    public async Task The_same_test_twice_is_reported()
    {
        _orders.AddAsync(default!).ReturnsForAnyArgs(false);
        Assert.Equal(RecordOutcome.Duplicate, (await _service.OrderAsync(Sample.Doctor, Sample.EncounterId, "CBC", null)).Outcome);
        await Told(Sample.PatientId, 0);
    }

    // ------------------------------------------------------------------ reception

    [Theory]
    [InlineData(Role.Patient), InlineData(Role.Doctor), InlineData(Role.Pharmacist), InlineData(Role.Admin)]
    public async Task Only_receptionists_handle_samples_and_results(Role role)
    {
        Stored(LabStatus.SampleCollected);
        var actor = Sample.ActorWith(role);
        Assert.Equal(RecordOutcome.AccessDenied, (await _service.GetWorklistAsync(actor)).Outcome);
        Assert.Equal(RecordOutcome.AccessDenied, (await _service.CollectAsync(actor, OrderId)).Outcome);
        Assert.Equal(RecordOutcome.AccessDenied, (await _service.UploadResultAsync(actor, OrderId, Pdf())).Outcome);
        await _files.DidNotReceiveWithAnyArgs().SaveAsync(default!, default!);
    }

    [Theory]
    [InlineData(LabStatus.Ordered), InlineData(LabStatus.ResultUploaded), InlineData(LabStatus.Reviewed)]
    public async Task A_result_needs_a_collected_sample_and_is_uploaded_once(LabStatus status)
    {
        Stored(status);
        Assert.Equal(RecordOutcome.Invalid, (await _service.UploadResultAsync(Reception, OrderId, Pdf())).Outcome);
        await _files.DidNotReceiveWithAnyArgs().SaveAsync(default!, default!);
    }

    [Fact]
    public async Task Uploading_a_result_stores_the_file_and_tells_doctor_and_patient()
    {
        Stored(LabStatus.SampleCollected);
        Assert.True((await _service.UploadResultAsync(Reception, OrderId, Pdf())).Succeeded);
        await _orders.Received(1).TryAttachResultAsync(OrderId, Arg.Is<ReportFile>(f => f.FileId == FileId && f.ContentType == "application/pdf" &&
            f.Size == ReportFileRulesTests.Pdf.Length && f.UploadedByUserId == Reception.Id && f.UploadedAt == Sample.Now));
        await Told(Sample.DoctorId);
        await Told(Sample.PatientId);
        await _files.DidNotReceiveWithAnyArgs().DeleteAsync(default!);
    }

    [Theory]
    [InlineData(true), InlineData(false)]
    public async Task A_file_that_is_not_attached_is_removed_again(bool throws)
    {
        Stored(LabStatus.SampleCollected);
        if (throws)
        {
            _orders.TryAttachResultAsync(default!, default!).ThrowsAsyncForAnyArgs(new TimeoutException());
            await Assert.ThrowsAsync<TimeoutException>(() => _service.UploadResultAsync(Reception, OrderId, Pdf()));
        }
        else
        {
            _orders.TryAttachResultAsync(default!, default!).ReturnsForAnyArgs(false);   // someone else was first
            Assert.Equal(RecordOutcome.Invalid, (await _service.UploadResultAsync(Reception, OrderId, Pdf())).Outcome);
        }
        await _files.Received(1).DeleteAsync(FileId);
        await Told(Sample.PatientId, 0);
    }

    [Fact]
    public async Task A_sample_already_collected_is_reported()
    {
        Stored(LabStatus.SampleCollected);
        _orders.TryCollectAsync(default!, default!, default!, default).ReturnsForAnyArgs(false);
        Assert.Equal(RecordOutcome.Invalid, (await _service.CollectAsync(Reception, OrderId)).Outcome);
    }

    // ------------------------------------------------------------------ viewing (F12)

    [Fact]
    public async Task Without_access_neither_list_details_nor_file_is_shown()
    {
        Stored(LabStatus.ResultUploaded);
        NoAccess();
        Assert.Equal(RecordOutcome.AccessDenied, (await _service.GetForPatientAsync(Sample.OtherDoctor, Sample.PatientId)).Outcome);
        Assert.Equal(RecordOutcome.AccessDenied, (await _service.GetForVisitAsync(Sample.OtherDoctor, Sample.EncounterId)).Outcome);
        Assert.Equal(RecordOutcome.AccessDenied, (await _service.GetAsync(Sample.OtherDoctor, OrderId)).Outcome);
        Assert.Equal(RecordOutcome.AccessDenied, (await _service.GetFileAsync(Sample.OtherDoctor, OrderId)).Outcome);
        await _files.DidNotReceiveWithAnyArgs().ReadAsync(default!);
        await _access.Received().CanViewAsync(Sample.OtherDoctor, Sample.PatientId, RecordArea.LabReport);
    }

    [Fact]
    public async Task The_file_is_returned_once_it_exists()
    {
        Stored(LabStatus.SampleCollected);
        Assert.Equal(RecordOutcome.NotFound, (await _service.GetFileAsync(Sample.Patient, OrderId)).Outcome);
        Stored(LabStatus.ResultUploaded);
        _files.ReadAsync(FileId).Returns((byte[]?)null);
        Assert.Equal(RecordOutcome.NotFound, (await _service.GetFileAsync(Sample.Patient, OrderId)).Outcome);   // content missing
        _files.ReadAsync(FileId).Returns([1, 2]);
        Assert.Equal([1, 2], (await _service.GetFileAsync(Sample.Patient, OrderId)).Value!.Content);
    }

    // ------------------------------------------------------------------ outside reports

    [Fact]
    public async Task A_patient_sends_an_outside_report_straight_to_review()
    {
        var result = await _service.UploadOutsideAsync(Sample.Patient, Sample.DoctorId, "Blood sugar", Pdf());
        Assert.True(result.Succeeded, result.Message);
        Assert.Equal((LabSource.Outside, LabStatus.ResultUploaded, Sample.PatientId, Sample.DoctorId, null, FileId),
            (_added!.Source, _added.Status, _added.PatientId, _added.DoctorId, _added.EncounterId, _added.File!.FileId));
        await Told(Sample.DoctorId);
    }

    [Theory]
    [InlineData(Sample.OtherDoctorId)]   // access removed
    [InlineData(Sample.UnknownId)]       // inactive account
    [InlineData(null)]
    public async Task Only_an_active_doctor_with_access_can_be_chosen(string? doctorId)
    {
        Assert.Equal(RecordOutcome.Invalid, (await _service.UploadOutsideAsync(Sample.Patient, doctorId, "Blood sugar", Pdf())).Outcome);
        await _files.DidNotReceiveWithAnyArgs().SaveAsync(default!, default!);
    }

    [Fact]
    public async Task Only_patients_upload_outside_reports() =>
        Assert.Equal(RecordOutcome.AccessDenied, (await _service.UploadOutsideAsync(Sample.Doctor, Sample.DoctorId, "x", Pdf())).Outcome);

    // ------------------------------------------------------------------ review

    [Fact]
    public async Task The_doctor_reviews_with_a_comment_and_the_patient_is_told()
    {
        Stored(LabStatus.ResultUploaded);
        Assert.True((await _service.ReviewAsync(Sample.Doctor, OrderId, " Normal ")).Succeeded);
        await _orders.Received(1).TryReviewAsync(OrderId, Sample.DoctorId, "Normal", Sample.Now);
        await Told(Sample.PatientId);
    }

    [Fact]
    public async Task Another_doctor_cannot_review_and_removed_access_stops_the_review()
    {
        Stored(LabStatus.ResultUploaded);
        Assert.Equal(RecordOutcome.NotTreatingDoctor, (await _service.ReviewAsync(Sample.OtherDoctor, OrderId, null)).Outcome);
        Assert.Equal(RecordOutcome.AccessDenied, (await _service.ReviewAsync(Sample.Patient, OrderId, null)).Outcome);
        NoAccess();
        Assert.Equal(RecordOutcome.AccessDenied, (await _service.ReviewAsync(Sample.Doctor, OrderId, null)).Outcome);
        await _orders.DidNotReceiveWithAnyArgs().TryReviewAsync(default!, default!, default, default);
    }

    [Theory]
    [InlineData(LabStatus.Ordered, 0), InlineData(LabStatus.SampleCollected, 0), InlineData(LabStatus.ResultUploaded, 1001)]
    public async Task A_review_needs_a_result_and_a_short_enough_comment(LabStatus status, int length)
    {
        Stored(status);
        Assert.Equal(RecordOutcome.Invalid, (await _service.ReviewAsync(Sample.Doctor, OrderId, new string('x', length))).Outcome);
        await _orders.DidNotReceiveWithAnyArgs().TryReviewAsync(default!, default!, default, default);
    }

    [Fact]
    public async Task A_second_review_is_refused_and_a_failed_notification_is_not()
    {
        Stored(LabStatus.ResultUploaded);
        _notifications.SendAsync(default!, default, default!, default!, default).ThrowsAsyncForAnyArgs(new TimeoutException());
        Assert.True((await _service.ReviewAsync(Sample.Doctor, OrderId, null)).Succeeded);
        _orders.TryReviewAsync(default!, default!, default, default).ReturnsForAnyArgs(false);
        Assert.Equal(RecordOutcome.Invalid, (await _service.ReviewAsync(Sample.Doctor, OrderId, null)).Outcome);
    }
}
