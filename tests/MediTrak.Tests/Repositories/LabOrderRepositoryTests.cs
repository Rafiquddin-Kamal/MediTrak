using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using MongoDB.Bson;

namespace MediTrack.Tests.Repositories;

/// <summary>F9 against real MongoDB: the step order, the once-per-visit index and GridFS.</summary>
[Collection("mongo")]
public class LabOrderRepositoryTests(MongoFixture mongo)
{
    private static string NewId() => ObjectId.GenerateNewId().ToString();

    private static LabOrder Order(string? encounterId = null, string key = "cbc", LabSource source = LabSource.Ordered, LabStatus status = LabStatus.Ordered) => new()
    {
        Id = NewId(), Source = source, Status = status, PatientId = NewId(), PatientName = "Pat", DoctorId = NewId(), DoctorName = "Dr",
        EncounterId = source == LabSource.Ordered ? encounterId ?? NewId() : null, TestName = key, TestKey = key, CreatedAt = Sample.Now
    };

    private static ReportFile File() => new() { FileId = NewId(), Name = "a.pdf", ContentType = "application/pdf", Size = 1, UploadedAt = Sample.Now, UploadedByUserId = NewId(), UploadedByName = "R" };

    [Fact]
    public async Task Steps_cannot_be_skipped_or_repeated()
    {
        var repo = new LabOrderRepository(mongo.Context);
        var order = Order();
        Assert.True(await repo.AddAsync(order));
        Assert.False(await repo.TryAttachResultAsync(order.Id!, File()));
        Assert.False(await repo.TryReviewAsync(order.Id!, order.DoctorId, null, Sample.Now));
        Assert.True(await repo.TryCollectAsync(order.Id!, NewId(), "R", Sample.Now));
        Assert.False(await repo.TryCollectAsync(order.Id!, NewId(), "R", Sample.Now));
        Assert.False(await repo.TryReviewAsync(order.Id!, order.DoctorId, null, Sample.Now));

        var uploads = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => repo.TryAttachResultAsync(order.Id!, File())));
        Assert.Single(uploads, u => u);
        Assert.False(await repo.TryReviewAsync(order.Id!, NewId(), null, Sample.Now));   // another doctor
        Assert.True(await repo.TryReviewAsync(order.Id!, order.DoctorId, "Fine", Sample.Now));
        Assert.False(await repo.TryReviewAsync(order.Id!, order.DoctorId, "Again", Sample.Now));

        var saved = await repo.GetByIdAsync(order.Id!);
        Assert.Equal((LabStatus.Reviewed, "Fine", "a.pdf"), (saved!.Status, saved.ReviewComment, saved.File!.Name));
    }

    [Fact]
    public async Task A_test_is_ordered_once_per_visit_but_outside_reports_may_repeat()
    {
        var repo = new LabOrderRepository(mongo.Context);
        var visit = NewId();
        var added = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => repo.AddAsync(Order(visit))));
        Assert.Single(added, a => a);
        Assert.True(await repo.AddAsync(Order(visit, "lipids")));
        Assert.True(await repo.AddAsync(Order()));
        Assert.Equal(2, (await repo.GetForVisitAsync(visit)).Count);
        Assert.True(await repo.AddAsync(Order(source: LabSource.Outside, status: LabStatus.ResultUploaded)));
        Assert.True(await repo.AddAsync(Order(source: LabSource.Outside, status: LabStatus.ResultUploaded)));
    }

    [Fact]
    public async Task Each_list_holds_only_its_own_step()
    {
        var repo = new LabOrderRepository(mongo.Context);
        var orders = Enum.GetValues<LabStatus>().Select(s => Order(status: s)).ToList();
        foreach (var o in orders) { o.DoctorId = orders[0].DoctorId; await repo.AddAsync(o); }

        var worklist = (await repo.GetWorklistAsync(1000)).Select(o => o.Id).ToList();
        Assert.Equal([true, true, false, false], orders.Select(o => worklist.Contains(o.Id)));
        Assert.Equal(orders[2].Id, Assert.Single(await repo.GetToReviewAsync(orders[0].DoctorId, 10)).Id);
    }

    [Fact]
    public async Task A_5_MB_file_is_stored_read_and_deleted()
    {
        var store = new GridFsReportFileStore(mongo.Context);
        var content = new byte[ReportFileRules.MaxBytes];
        new Random(1).NextBytes(content);
        var id = await store.SaveAsync("রিপোর্ট.pdf", content);
        var read = await store.ReadAsync(id);
        Assert.True(read is not null && content.SequenceEqual(read));
        await store.DeleteAsync(id);
        Assert.Null(await store.ReadAsync(id));
    }
}
