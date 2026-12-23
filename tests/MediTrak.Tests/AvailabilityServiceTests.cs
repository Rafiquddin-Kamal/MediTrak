using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using NSubstitute;

namespace MediTrack.Tests;

public sealed class AvailabilityServiceTests
{
    private const string DoctorId = "64b000000000000000000011";
    private const string HospitalA = "64b000000000000000000021";
    private const string HospitalB = "64b000000000000000000022";
    private const string TemplateA = "64b000000000000000000031";
    private const string TemplateB = "64b000000000000000000032";
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IDoctorProfileRepository _doctors = Substitute.For<IDoctorProfileRepository>();
    private readonly IAvailabilityTemplateRepository _templates = Substitute.For<IAvailabilityTemplateRepository>();
    private readonly ISlotRepository _slots = Substitute.For<ISlotRepository>();
    private readonly IDoctorLeaveRepository _leave = Substitute.For<IDoctorLeaveRepository>();
    private readonly FixedClock _clock = new(new DateTime(2026, 3, 10, 2, 0, 0, DateTimeKind.Utc)); // 08:00 Dhaka
    private readonly List<Slot> _inserted = [];
    private readonly AvailabilityService _service;

    public AvailabilityServiceTests()
    {
        _service = new AvailabilityService(_users, _doctors, _templates, _slots, _leave, new ClinicTime("Asia/Dhaka"), _clock);
        _leave.GetOverlappingLeavePeriodsAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<DateTime>()).Returns([]);
        _users.GetByIdAsync(DoctorId).Returns(new User { Id = DoctorId, Name = "Dr One", Role = Role.Doctor, IsActive = true });
        _doctors.GetByUserIdAsync(DoctorId).Returns(new DoctorProfile { Id = DoctorId, VerificationStatus = DoctorVerificationStatus.Approved });
        _templates.GetActiveByDoctorAsync(DoctorId).Returns([Template(TemplateA, HospitalA, DayOfWeek.Tuesday, "09:00", "12:00", 60)]);
        _slots.GetOverlappingAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<DateTime>()).Returns(_ => _inserted.ToList());
        _slots.InsertIfAbsentAsync(Arg.Any<IReadOnlyCollection<Slot>>()).Returns(call =>
        {
            var slots = call.Arg<IReadOnlyCollection<Slot>>();
            var fresh = slots.Where(s => !_inserted.Any(x => x.DoctorId == s.DoctorId && x.StartUtc == s.StartUtc)).ToList();
            _inserted.AddRange(fresh);
            return fresh.Count;
        });
    }

    [Fact]
    public async Task Generation_creates_slots_and_skips_break_period()
    {
        var template = Template(TemplateA, HospitalA, DayOfWeek.Tuesday, "09:00", "12:00", 30);
        template.Breaks = [new AvailabilityBreak { StartTime = "10:00", EndTime = "10:30" }];
        _templates.GetActiveByDoctorAsync(DoctorId).Returns([template]);

        var result = await _service.GenerateSlotsAsync(DoctorId);

        Assert.True(
    result.Succeeded,
    $"Outcome: {result.Outcome}; Message: {result.Message}");
        Assert.Equal(10, result.CreatedCount); // five slots on each of the two Tuesdays in the 14-day horizon
        Assert.DoesNotContain(_inserted, s => s.StartUtc == new DateTime(2026, 3, 10, 4, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public async Task Generation_skips_slots_overlapping_a_persisted_doctor_leave_period()
    {
        var template = Template(TemplateA, HospitalA, DayOfWeek.Tuesday, "09:00", "12:00", 30);
        _templates.GetActiveByDoctorAsync(DoctorId).Returns([template]);
        _leave.GetOverlappingLeavePeriodsAsync(DoctorId, Arg.Any<DateTime>(), Arg.Any<DateTime>()).Returns([
            new DoctorLeavePeriod { DoctorId = DoctorId, StartUtc = new DateTime(2026, 3, 10, 3, 30, 0, DateTimeKind.Utc),
                EndUtc = new DateTime(2026, 3, 10, 4, 30, 0, DateTimeKind.Utc) }
        ]);

        var result = await _service.GenerateSlotsAsync(DoctorId);

        Assert.True(result.Succeeded);
        Assert.Equal(10, result.CreatedCount);
        Assert.Contains("skipped because the doctor reported leave", result.Message);
        Assert.DoesNotContain(_inserted, slot => slot.StartUtc == new DateTime(2026, 3, 10, 3, 30, 0, DateTimeKind.Utc));
        Assert.DoesNotContain(_inserted, slot => slot.StartUtc == new DateTime(2026, 3, 10, 4, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public async Task Back_to_back_slots_are_allowed()
    {
        var result = await _service.GenerateSlotsAsync(DoctorId);
        Assert.True(result.Succeeded);
        Assert.Equal(6, result.CreatedCount);
        Assert.Equal(_inserted[0].EndUtc, _inserted[1].StartUtc);
        Assert.Equal(_inserted[1].EndUtc, _inserted[2].StartUtc);
    }

    [Fact]
    public async Task Existing_overlap_at_another_hospital_is_skipped()
    {
        var existing = new Slot
        {
            DoctorId = DoctorId, HospitalId = HospitalB, AvailabilityTemplateId = TemplateB,
            StartUtc = new DateTime(2026, 3, 10, 3, 30, 0, DateTimeKind.Utc),
            EndUtc = new DateTime(2026, 3, 10, 4, 0, 0, DateTimeKind.Utc), Status = SlotStatus.Booked
        };
        _slots.GetOverlappingAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<DateTime>()).Returns([existing]);

        var result = await _service.GenerateSlotsAsync(DoctorId);

        Assert.True(result.Succeeded);
        Assert.Equal(5, result.CreatedCount); // one collision on the first Tuesday; three slots on the next
        Assert.Equal(1, result.SkippedConflictCount);
    }

    [Fact]
    public async Task Running_generation_twice_does_not_create_duplicates()
    {
        var first = await _service.GenerateSlotsAsync(DoctorId);
        var second = await _service.GenerateSlotsAsync(DoctorId);
        Assert.Equal(6, first.CreatedCount);
        Assert.Equal(0, second.CreatedCount);
        Assert.Equal(6, _inserted.Count);
    }

    [Fact]
    public async Task Second_run_reports_existing_slots_not_conflicts()
    {
        await _service.GenerateSlotsAsync(DoctorId);
        var second = await _service.GenerateSlotsAsync(DoctorId);
        Assert.Equal(6, second.AlreadyExistedCount);
        Assert.Equal(0, second.SkippedConflictCount);
        Assert.DoesNotContain("overlap", second.Message);
    }

    [Fact]
    public async Task Unapproved_doctor_cannot_publish_slots()
    {
        _doctors.GetByUserIdAsync(DoctorId).Returns(new DoctorProfile { Id = DoctorId, VerificationStatus = DoctorVerificationStatus.Pending });
        var result = await _service.GenerateSlotsAsync(DoctorId);
        Assert.Equal(AvailabilityOutcome.NotApproved, result.Outcome);
        Assert.Empty(_inserted);
    }

    private static AvailabilityTemplate Template(string id, string hospital, DayOfWeek day, string start, string end, int duration) => new()
    {
        Id = id, DoctorId = DoctorId, HospitalId = hospital, DayOfWeek = day,
        StartTime = start, EndTime = end, SlotDurationMinutes = duration, IsActive = true
    };
}
