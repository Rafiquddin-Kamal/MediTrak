using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using NSubstitute;

namespace MediTrack.Tests;

public sealed class AvailabilityManagementServiceTests
{
    private const string DoctorId = "64b000000000000000000011";
    private const string HospitalA = "64b000000000000000000021";
    private const string HospitalB = "64b000000000000000000022";
    private readonly IDoctorProfileRepository _doctors = Substitute.For<IDoctorProfileRepository>();
    private readonly IAvailabilityTemplateRepository _templates = Substitute.For<IAvailabilityTemplateRepository>();
    private readonly IHospitalRepository _hospitals = Substitute.For<IHospitalRepository>();
    private readonly AvailabilityManagementService _service;

    public AvailabilityManagementServiceTests()
    {
        _service = new AvailabilityManagementService(_doctors, _templates, _hospitals,
            new FixedClock(new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc)));
        _doctors.GetByUserIdAsync(DoctorId).Returns(new DoctorProfile
        {
            Id = DoctorId, VerificationStatus = DoctorVerificationStatus.Approved
        });
        _hospitals.GetByIdAsync(HospitalA).Returns(new Hospital { Id = HospitalA, Name = "Hospital A", IsActive = true });
        _hospitals.GetByIdAsync(HospitalB).Returns(new Hospital { Id = HospitalB, Name = "Hospital B", IsActive = true });
        _templates.GetActiveByDoctorAsync(DoctorId).Returns([]);
    }

    [Fact]
    public async Task Creates_a_valid_weekly_template()
    {
        var result = await _service.CreateAsync(DoctorId, Template(HospitalA, "09:00", "12:00"));
        Assert.True(result.Succeeded);
        Assert.Equal(DoctorId, result.Template!.DoctorId);
        Assert.False(string.IsNullOrWhiteSpace(result.Template.Id));
        await _templates.Received(1).CreateAsync(Arg.Is<AvailabilityTemplate>(t => t.IsActive && t.StartTime == "09:00"));
    }

    [Fact]
    public async Task Rejects_overlapping_schedule_at_another_hospital()
    {
        var existing = Template(HospitalA, "09:00", "12:00");
        existing.Id = "64b000000000000000000031";
        _templates.GetActiveByDoctorAsync(DoctorId).Returns([existing]);

        var result = await _service.CreateAsync(DoctorId, Template(HospitalB, "11:00", "13:00"));

        Assert.Equal(AvailabilityManagementOutcome.Conflict, result.Outcome);
        Assert.Contains("Hospital A", result.Message);                // the hospital's name, not its database id
        Assert.DoesNotContain(HospitalA, result.Message);
        await _templates.DidNotReceive().CreateAsync(Arg.Any<AvailabilityTemplate>());
    }

    [Fact]
    public async Task Allows_back_to_back_schedules()
    {
        var existing = Template(HospitalA, "09:00", "12:00");
        existing.Id = "64b000000000000000000031";
        _templates.GetActiveByDoctorAsync(DoctorId).Returns([existing]);

        var result = await _service.CreateAsync(DoctorId, Template(HospitalB, "12:00", "14:00"));

        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task Rejects_break_outside_working_hours()
    {
        var template = Template(HospitalA, "09:00", "12:00");
        template.Breaks = [new AvailabilityBreak { StartTime = "11:30", EndTime = "12:30" }];

        var result = await _service.CreateAsync(DoctorId, template);

        Assert.Equal(AvailabilityManagementOutcome.Invalid, result.Outcome);
    }

    [Fact]
    public async Task Rejects_unapproved_doctor()
    {
        _doctors.GetByUserIdAsync(DoctorId).Returns(new DoctorProfile
        {
            Id = DoctorId, VerificationStatus = DoctorVerificationStatus.Pending
        });

        var result = await _service.CreateAsync(DoctorId, Template(HospitalA, "09:00", "12:00"));

        Assert.Equal(AvailabilityManagementOutcome.NotApproved, result.Outcome);
    }

    [Fact]
    public async Task Deactivates_only_a_template_owned_by_the_doctor()
    {
        var existing = Template(HospitalA, "09:00", "12:00");
        existing.Id = "64b000000000000000000031";
        existing.DoctorId = DoctorId;
        _templates.GetByIdAsync(existing.Id).Returns(existing);

        var result = await _service.SetActiveAsync(DoctorId, existing.Id, false);

        Assert.True(result.Succeeded);
        Assert.False(existing.IsActive);
        await _templates.Received(1).ReplaceAsync(existing);
    }

    private static AvailabilityTemplate Template(string hospitalId, string start, string end) => new()
    {
        DoctorId = DoctorId, HospitalId = hospitalId, DayOfWeek = DayOfWeek.Monday,
        StartTime = start, EndTime = end, SlotDurationMinutes = 30, IsActive = true
    };
}
