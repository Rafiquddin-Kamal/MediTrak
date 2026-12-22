using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using NSubstitute;

namespace MediTrack.Tests.Services;

/// <summary>
/// F4 – the real DoctorSearchService with substitute repositories and a fixed clock.
/// Sample.Now = Tue 10 Mar 2026 10:00 UTC = 16:00 Dhaka, so "today" is 10 Mar and the window ends 24 Mar 16:00 Dhaka.
/// The slot repository substitute applies the same filters as the real query, so the service's range can be checked.
/// </summary>
public class DoctorSearchServiceTests
{
    private const string HospitalA = "64b000000000000000000021";
    private const string HospitalB = "64b000000000000000000022";
    private const string ThirdDoctorId = "64b000000000000000000013";
    private static readonly RecordActor Receptionist = new("64b000000000000000000031", "Desk", Role.Receptionist);
    private static readonly RecordActor Doctor = new(Sample.DoctorId, "Dr. One", Role.Doctor);
    private static readonly RecordActor Admin = new("64b000000000000000000041", "Admin", Role.Admin);

    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IDoctorProfileRepository _doctors = Substitute.For<IDoctorProfileRepository>();
    private readonly ISlotRepository _slots = Substitute.For<ISlotRepository>();
    private readonly IHospitalRepository _hospitals = Substitute.For<IHospitalRepository>();
    private readonly IAppointmentService _appointments = Substitute.For<IAppointmentService>();
    private readonly FixedClock _clock = new(Sample.Now);
    private readonly DoctorSearchService _service;

    private readonly List<DoctorProfile> _profiles = [];
    private readonly List<User> _doctorUsers = [];
    private readonly List<Slot> _storedSlots = [];

    // The range and hospital the service last asked the slot repository for.
    private DateTime _askedFrom, _askedTo;
    private string? _askedHospital;

    public DoctorSearchServiceTests()
    {
        _service = new DoctorSearchService(_users, _doctors, _slots, _hospitals, _appointments, new ClinicTime("Asia/Dhaka"), _clock);

        _hospitals.GetActiveAsync().Returns([
            new Hospital { Id = HospitalA, Name = "Alpha Hospital", IsActive = true },
            new Hospital { Id = HospitalB, Name = "Beta Hospital", IsActive = true }
        ]);

        // Mirrors DoctorProfileRepository.SearchApprovedAsync: Approved only, specialty ignoring case, fee ≤ max.
        _doctors.SearchApprovedAsync(Arg.Any<string?>(), Arg.Any<decimal?>()).Returns(call =>
        {
            var specialty = call.ArgAt<string?>(0);
            var maxFee = call.ArgAt<decimal?>(1);
            return _profiles
                .Where(p => p.VerificationStatus == DoctorVerificationStatus.Approved)
                .Where(p => string.IsNullOrWhiteSpace(specialty) || string.Equals(p.Specialty, specialty.Trim(), StringComparison.OrdinalIgnoreCase))
                .Where(p => maxFee is null || p.ConsultationFee <= maxFee)
                .ToList();
        });
        _users.GetByIdsAsync(Arg.Any<IEnumerable<string>>()).Returns(call =>
        {
            var ids = call.Arg<IEnumerable<string>>().ToHashSet();
            return _doctorUsers.Where(u => ids.Contains(u.Id!)).ToList();
        });

        // Mirrors SlotRepository.GetEarliestOpenPerDoctorAsync.
        _slots.GetEarliestOpenPerDoctorAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<string?>(), Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(call =>
            {
                var ids = call.ArgAt<IReadOnlyCollection<string>>(0);
                _askedHospital = call.ArgAt<string?>(1);
                _askedFrom = call.ArgAt<DateTime>(2);
                _askedTo = call.ArgAt<DateTime>(3);
                return _storedSlots
                    .Where(s => ids.Contains(s.DoctorId) && s.Status == SlotStatus.Open && s.StartUtc > _askedFrom && s.StartUtc < _askedTo)
                    .Where(s => _askedHospital is null || s.HospitalId == _askedHospital)
                    .GroupBy(s => s.DoctorId)
                    .Select(g => g.OrderBy(s => s.StartUtc).First())
                    .ToList();
            });
    }

    // ------------------------------------------------------------------ helpers

    private void AddDoctor(string id, string name, string specialty = "Cardiology", decimal fee = 1000m,
        DoctorVerificationStatus status = DoctorVerificationStatus.Approved, bool active = true,
        double rating = 0, int ratingCount = 0)
    {
        _profiles.Add(new DoctorProfile
        {
            Id = id, Specialty = specialty, ConsultationFee = fee, LicenceNumber = "L-" + id,
            VerificationStatus = status, RatingAverage = rating, RatingCount = ratingCount
        });
        _doctorUsers.Add(new User { Id = id, Name = name, Email = $"{id}@test.local", Role = Role.Doctor, IsActive = active });
    }

    private Slot AddSlot(string doctorId, DateTime startUtc, string hospitalId = HospitalA, SlotStatus status = SlotStatus.Open)
    {
        var slot = new Slot
        {
            Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(), DoctorId = doctorId, HospitalId = hospitalId,
            AvailabilityTemplateId = Sample.UnknownId, StartUtc = startUtc, EndUtc = startUtc.AddMinutes(30), Status = status
        };
        _storedSlots.Add(slot);
        return slot;
    }

    private async Task<IReadOnlyList<DoctorSearchResult>> Search(DoctorSearchCriteria? criteria = null)
    {
        var result = await _service.SearchAsync(Sample.Patient, criteria ?? new DoctorSearchCriteria());
        Assert.True(result.Succeeded, result.Message);
        return result.Value!;
    }

    private async Task<IEnumerable<string>> SearchIds(DoctorSearchCriteria? criteria = null) =>
        (await Search(criteria)).Select(r => r.DoctorId);

    private async Task AssertInvalid(DoctorSearchCriteria criteria)
    {
        var result = await _service.SearchAsync(Sample.Patient, criteria);
        Assert.Equal(AppointmentOutcome.Invalid, result.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
        await _slots.DidNotReceiveWithAnyArgs().GetEarliestOpenPerDoctorAsync(default!, default, default, default);
    }

    /// <summary>A Dhaka day relative to today (10 Mar 2026).</summary>
    private static DateOnly Day(int offset) => new DateOnly(2026, 3, 10).AddDays(offset);

    // ------------------------------------------------------------------ rule 1: patients only

    public static TheoryData<RecordActor> NotPatients => new() { Receptionist, Doctor, Admin };

    [Theory]
    [MemberData(nameof(NotPatients))]
    public async Task Search_is_refused_for_other_roles(RecordActor actor)
    {
        AddDoctor(Sample.DoctorId, "Dr. One");
        AddSlot(Sample.DoctorId, Sample.Now.AddHours(1));
        var result = await _service.SearchAsync(actor, new DoctorSearchCriteria());
        Assert.Equal(AppointmentOutcome.AccessDenied, result.Outcome);
        await _doctors.DidNotReceiveWithAnyArgs().SearchApprovedAsync(default, default);
    }

    [Theory]
    [MemberData(nameof(NotPatients))]
    public async Task Filter_options_are_refused_for_other_roles(RecordActor actor) =>
        Assert.Equal(AppointmentOutcome.AccessDenied, (await _service.GetFilterOptionsAsync(actor)).Outcome);

    [Theory]
    [MemberData(nameof(NotPatients))]
    public async Task Book_earliest_is_refused_for_other_roles(RecordActor actor)
    {
        var result = await _service.BookEarliestAsync(actor, "64b0000000000000000000c1");
        Assert.Equal(AppointmentOutcome.AccessDenied, result.Outcome);
        await _appointments.DidNotReceiveWithAnyArgs().BookAsync(default!, default!, default);
    }

    // ------------------------------------------------------------------ filter options

    [Fact]
    public async Task Filter_options_list_each_specialty_once_sorted_and_the_active_hospitals()
    {
        _doctors.GetApprovedSpecialtiesAsync().Returns(["Orthopedics", "cardiology", " Cardiology ", "", "Anaesthesia"]);
        var options = (await _service.GetFilterOptionsAsync(Sample.Patient)).Value!;
        Assert.Equal(["Anaesthesia", "cardiology", "Orthopedics"], options.Specialties);
        Assert.Equal(["Alpha Hospital", "Beta Hospital"], options.Hospitals.Select(h => h.Name));
    }

    [Fact]
    public void Search_days_run_from_today_to_the_end_of_the_window()
    {
        Assert.Equal(Day(0), _service.FirstSearchDay);
        Assert.Equal(Day(DoctorSearchService.SearchWindowDays), _service.LastSearchDay);
    }

    // ------------------------------------------------------------------ rule 3: who is shown

    [Fact]
    public async Task No_filters_returns_every_approved_doctor_with_an_open_slot()
    {
        AddDoctor(Sample.DoctorId, "Dr. One");
        AddDoctor(Sample.OtherDoctorId, "Dr. Two", "Orthopedics");
        AddSlot(Sample.DoctorId, Sample.Now.AddHours(3));
        AddSlot(Sample.OtherDoctorId, Sample.Now.AddDays(2));

        var results = await Search();
        Assert.Equal([Sample.DoctorId, Sample.OtherDoctorId], results.Select(r => r.DoctorId));
        Assert.Equal(Sample.Now, _askedFrom);
        Assert.Equal(Sample.Now.AddDays(14), _askedTo);
        Assert.Null(_askedHospital);
    }

    [Theory]
    [InlineData(DoctorVerificationStatus.Pending), InlineData(DoctorVerificationStatus.Rejected), InlineData(DoctorVerificationStatus.Suspended)]
    public async Task Unapproved_doctor_is_hidden(DoctorVerificationStatus status)
    {
        AddDoctor(Sample.DoctorId, "Dr. One", status: status);
        AddSlot(Sample.DoctorId, Sample.Now.AddHours(1));
        Assert.Empty(await Search());
    }

    [Fact]
    public async Task Inactive_doctor_account_is_hidden()
    {
        AddDoctor(Sample.DoctorId, "Dr. One", active: false);
        AddSlot(Sample.DoctorId, Sample.Now.AddHours(1));
        Assert.Empty(await Search());
    }

    [Fact]
    public async Task Profile_whose_user_is_not_a_doctor_is_hidden()
    {
        AddDoctor(Sample.DoctorId, "Dr. One");
        _doctorUsers[0].Role = Role.Patient;
        AddSlot(Sample.DoctorId, Sample.Now.AddHours(1));
        Assert.Empty(await Search());
    }

    [Fact]
    public async Task Doctor_without_open_slots_is_hidden()
    {
        AddDoctor(Sample.DoctorId, "Dr. One");
        AddDoctor(Sample.OtherDoctorId, "Dr. Two");
        AddSlot(Sample.OtherDoctorId, Sample.Now.AddHours(1));
        Assert.Equal([Sample.OtherDoctorId], await SearchIds());
    }

    [Theory]
    [InlineData(SlotStatus.Booked), InlineData(SlotStatus.Held), InlineData(SlotStatus.Blocked)]
    public async Task Doctor_whose_slots_are_all_taken_is_hidden(SlotStatus status)
    {
        AddDoctor(Sample.DoctorId, "Dr. One");
        AddSlot(Sample.DoctorId, Sample.Now.AddHours(1), status: status);
        Assert.Empty(await Search());
    }

    [Fact]
    public async Task Slot_starting_exactly_now_does_not_count_but_one_minute_later_does()
    {
        AddDoctor(Sample.DoctorId, "Dr. One");
        AddSlot(Sample.DoctorId, Sample.Now);
        Assert.Empty(await Search());

        var later = AddSlot(Sample.DoctorId, Sample.Now.AddMinutes(1));
        Assert.Equal(later.Id, Assert.Single(await Search()).EarliestSlot.SlotId);
    }

    [Fact]
    public async Task Slot_beyond_the_booking_window_does_not_count()
    {
        AddDoctor(Sample.DoctorId, "Dr. One");
        AddSlot(Sample.DoctorId, Sample.Now.AddDays(14));
        Assert.Empty(await Search());
    }

    [Fact]
    public async Task Result_shows_the_doctor_and_the_earliest_open_slot()
    {
        AddDoctor(Sample.DoctorId, "Dr. One", "Cardiology", 1500m, rating: 4.5, ratingCount: 8);
        AddSlot(Sample.DoctorId, Sample.Now.AddHours(1), status: SlotStatus.Booked);
        var earliestOpen = AddSlot(Sample.DoctorId, Sample.Now.AddHours(2), HospitalB);
        AddSlot(Sample.DoctorId, Sample.Now.AddHours(3));

        var result = Assert.Single(await Search());
        Assert.Equal(("Dr. One", "Cardiology", 1500m, 4.5, 8), (result.Name, result.Specialty, result.ConsultationFee, result.RatingAverage, result.RatingCount));
        Assert.Equal(new EarliestSlot(earliestOpen.Id!, HospitalB, "Beta Hospital", earliestOpen.StartUtc, earliestOpen.EndUtc), result.EarliestSlot);
    }

    [Fact]
    public async Task No_matching_profiles_skips_the_slot_query()
    {
        Assert.Empty(await Search(new DoctorSearchCriteria { Specialty = "Dermatology" }));
        await _slots.DidNotReceiveWithAnyArgs().GetEarliestOpenPerDoctorAsync(default!, default, default, default);
    }

    // ------------------------------------------------------------------ rule 2: each filter

    [Theory]
    [InlineData("Cardiology"), InlineData("cardiology"), InlineData("  CARDIOLOGY ")]
    public async Task Specialty_filter_matches_ignoring_case(string specialty)
    {
        AddDoctor(Sample.DoctorId, "Dr. One", "Cardiology");
        AddDoctor(Sample.OtherDoctorId, "Dr. Two", "Orthopedics");
        AddSlot(Sample.DoctorId, Sample.Now.AddHours(1));
        AddSlot(Sample.OtherDoctorId, Sample.Now.AddHours(1));
        Assert.Equal([Sample.DoctorId], await SearchIds(new DoctorSearchCriteria { Specialty = specialty }));
    }

    [Fact]
    public async Task Hospital_filter_uses_the_earliest_slot_at_that_hospital()
    {
        AddDoctor(Sample.DoctorId, "Dr. One");
        AddDoctor(Sample.OtherDoctorId, "Dr. Two");
        AddSlot(Sample.DoctorId, Sample.Now.AddHours(1), HospitalA);
        var atB = AddSlot(Sample.DoctorId, Sample.Now.AddDays(1), HospitalB);
        AddSlot(Sample.OtherDoctorId, Sample.Now.AddHours(1), HospitalA);

        var result = Assert.Single(await Search(new DoctorSearchCriteria { HospitalId = HospitalB }));
        Assert.Equal(atB.Id, result.EarliestSlot.SlotId);
        Assert.Equal("Beta Hospital", result.EarliestSlot.HospitalName);
        Assert.Equal(HospitalB, _askedHospital);
    }

    [Theory]
    [InlineData("not-an-id"), InlineData("64b0000000000000000000ff")]
    public async Task Unknown_hospital_is_invalid(string hospitalId) =>
        await AssertInvalid(new DoctorSearchCriteria { HospitalId = hospitalId });

    [Fact]
    public async Task Max_fee_includes_a_fee_equal_to_it_and_excludes_one_taka_more()
    {
        AddDoctor(Sample.DoctorId, "Dr. One", fee: 1000m);
        AddDoctor(Sample.OtherDoctorId, "Dr. Two", fee: 1001m);
        AddSlot(Sample.DoctorId, Sample.Now.AddHours(1));
        AddSlot(Sample.OtherDoctorId, Sample.Now.AddHours(1));
        Assert.Equal([Sample.DoctorId], await SearchIds(new DoctorSearchCriteria { MaxFee = 1000m }));
    }

    [Fact]
    public async Task Max_fee_of_zero_is_allowed()
    {
        AddDoctor(Sample.DoctorId, "Dr. One", fee: 0m);
        AddSlot(Sample.DoctorId, Sample.Now.AddHours(1));
        Assert.Equal([Sample.DoctorId], await SearchIds(new DoctorSearchCriteria { MaxFee = 0m }));
    }

    [Fact]
    public async Task Negative_max_fee_is_invalid() =>
        await AssertInvalid(new DoctorSearchCriteria { MaxFee = -1m });

    [Fact]
    public async Task Date_filter_shows_the_earliest_slot_on_that_dhaka_day()
    {
        AddDoctor(Sample.DoctorId, "Dr. One");
        AddSlot(Sample.DoctorId, Sample.Now.AddHours(1));                          // today
        var dayTwo = AddSlot(Sample.DoctorId, new DateTime(2026, 3, 12, 3, 0, 0, DateTimeKind.Utc)); // 12 Mar 09:00 Dhaka

        var result = Assert.Single(await Search(new DoctorSearchCriteria { Date = Day(2) }));
        Assert.Equal(dayTwo.Id, result.EarliestSlot.SlotId);
        // 12 Mar 00:00–24:00 Dhaka = 11 Mar 18:00 UTC – 12 Mar 18:00 UTC.
        Assert.Equal(new DateTime(2026, 3, 11, 18, 0, 0, DateTimeKind.Utc), _askedFrom);
        Assert.Equal(new DateTime(2026, 3, 12, 18, 0, 0, DateTimeKind.Utc), _askedTo);
    }

    [Fact]
    public async Task Date_filter_uses_the_dhaka_day_not_the_utc_day()
    {
        AddDoctor(Sample.DoctorId, "Dr. One");
        // 11 Mar 19:00 UTC is already 12 Mar 01:00 in Dhaka.
        AddSlot(Sample.DoctorId, new DateTime(2026, 3, 11, 19, 0, 0, DateTimeKind.Utc));
        Assert.Empty(await Search(new DoctorSearchCriteria { Date = Day(1) }));
        Assert.Single(await Search(new DoctorSearchCriteria { Date = Day(2) }));
    }

    [Fact]
    public async Task Today_is_searched_from_now_not_from_midnight()
    {
        AddDoctor(Sample.DoctorId, "Dr. One");
        AddSlot(Sample.DoctorId, Sample.Now.AddHours(-2)); // this morning, already over
        var tonight = AddSlot(Sample.DoctorId, Sample.Now.AddHours(1));

        Assert.Equal(tonight.Id, Assert.Single(await Search(new DoctorSearchCriteria { Date = Day(0) })).EarliestSlot.SlotId);
        Assert.Equal(Sample.Now, _askedFrom);
    }

    [Fact]
    public async Task Last_day_is_searched_only_until_the_window_ends()
    {
        AddDoctor(Sample.DoctorId, "Dr. One");
        AddSlot(Sample.DoctorId, Sample.Now.AddDays(14)); // 24 Mar 16:00 Dhaka: the window has ended
        var lastDayMorning = AddSlot(Sample.DoctorId, Sample.Now.AddDays(14).AddHours(-6));

        var result = Assert.Single(await Search(new DoctorSearchCriteria { Date = Day(14) }));
        Assert.Equal(lastDayMorning.Id, result.EarliestSlot.SlotId);
        Assert.Equal(Sample.Now.AddDays(14), _askedTo);
    }

    [Fact]
    public async Task Yesterday_is_invalid() => await AssertInvalid(new DoctorSearchCriteria { Date = Day(-1) });

    [Fact]
    public async Task Day_after_the_window_is_invalid() => await AssertInvalid(new DoctorSearchCriteria { Date = Day(15) });

    [Fact]
    public async Task Filters_are_combined()
    {
        AddDoctor(Sample.DoctorId, "Dr. Match", "Cardiology", 1200m);
        AddDoctor(Sample.OtherDoctorId, "Dr. Too Expensive", "Cardiology", 2000m);
        AddDoctor(ThirdDoctorId, "Dr. Wrong Hospital", "Cardiology", 1000m);
        var tomorrow = new DateTime(2026, 3, 11, 4, 0, 0, DateTimeKind.Utc);
        AddSlot(Sample.DoctorId, tomorrow, HospitalB);
        AddSlot(Sample.OtherDoctorId, tomorrow, HospitalB);
        AddSlot(ThirdDoctorId, tomorrow, HospitalA);

        Assert.Equal([Sample.DoctorId], await SearchIds(new DoctorSearchCriteria
        {
            Specialty = "cardiology", HospitalId = HospitalB, MaxFee = 1500m, Date = Day(1)
        }));
    }

    // ------------------------------------------------------------------ rule 4: ranking

    [Fact]
    public async Task Earliest_slot_comes_first_whatever_the_rating()
    {
        AddDoctor(Sample.DoctorId, "Dr. Later", rating: 5.0, ratingCount: 20);
        AddDoctor(Sample.OtherDoctorId, "Dr. Sooner");
        AddSlot(Sample.DoctorId, Sample.Now.AddHours(2));
        AddSlot(Sample.OtherDoctorId, Sample.Now.AddHours(1));
        Assert.Equal([Sample.OtherDoctorId, Sample.DoctorId], await SearchIds());
    }

    [Fact]
    public async Task Tie_is_broken_by_higher_rating()
    {
        AddDoctor(Sample.DoctorId, "Dr. Lower", rating: 3.9, ratingCount: 10);
        AddDoctor(Sample.OtherDoctorId, "Dr. Higher", rating: 4.6, ratingCount: 2);
        AddSlot(Sample.DoctorId, Sample.Now.AddHours(1));
        AddSlot(Sample.OtherDoctorId, Sample.Now.AddHours(1));
        Assert.Equal([Sample.OtherDoctorId, Sample.DoctorId], await SearchIds());
    }

    [Fact]
    public async Task Unrated_doctor_comes_after_a_rated_one_on_a_tie_even_a_low_rating()
    {
        AddDoctor(Sample.DoctorId, "Dr. A Unrated");
        AddDoctor(Sample.OtherDoctorId, "Dr. Z Rated", rating: 1.0, ratingCount: 1);
        AddSlot(Sample.DoctorId, Sample.Now.AddHours(1));
        AddSlot(Sample.OtherDoctorId, Sample.Now.AddHours(1));
        Assert.Equal([Sample.OtherDoctorId, Sample.DoctorId], await SearchIds());
    }

    [Fact]
    public async Task Unrated_doctor_with_an_earlier_slot_still_comes_first()
    {
        AddDoctor(Sample.DoctorId, "Dr. Unrated");
        AddDoctor(Sample.OtherDoctorId, "Dr. Rated", rating: 5.0, ratingCount: 3);
        AddSlot(Sample.DoctorId, Sample.Now.AddMinutes(30));
        AddSlot(Sample.OtherDoctorId, Sample.Now.AddHours(1));
        Assert.Equal([Sample.DoctorId, Sample.OtherDoctorId], await SearchIds());
    }

    [Fact]
    public async Task Same_slot_and_rating_are_ordered_by_name()
    {
        AddDoctor(Sample.DoctorId, "Dr. Zaman");
        AddDoctor(Sample.OtherDoctorId, "Dr. Ahmed");
        AddDoctor(ThirdDoctorId, "dr. Begum");
        AddSlot(Sample.DoctorId, Sample.Now.AddHours(1));
        AddSlot(Sample.OtherDoctorId, Sample.Now.AddHours(1));
        AddSlot(ThirdDoctorId, Sample.Now.AddHours(1));
        Assert.Equal([Sample.OtherDoctorId, ThirdDoctorId, Sample.DoctorId], await SearchIds());
    }

    [Fact]
    public void Stale_average_without_reviews_is_treated_as_unrated()
    {
        var at = Sample.Now.AddHours(1);
        var slot = new EarliestSlot("s", HospitalA, "Alpha Hospital", at, at.AddMinutes(30));
        var ranked = DoctorSearchService.Rank([
            new DoctorSearchResult("1", "Dr. A", "x", 0, 4.9, 0, slot), // average left over, no reviews
            new DoctorSearchResult("2", "Dr. B", "x", 0, 2.0, 1, slot)
        ]);
        Assert.Equal(["2", "1"], ranked.Select(r => r.DoctorId));
    }

    // ------------------------------------------------------------------ rule 5: book earliest

    private void BookingReturns(AppointmentResult<Appointment> result) =>
        _appointments.BookAsync(default!, default!, default).ReturnsForAnyArgs(result);

    [Fact]
    public async Task Book_earliest_books_that_slot_through_F2_for_the_patient_themselves()
    {
        var appointment = new Appointment { Id = "64b0000000000000000000d1", DoctorName = "Dr. One" };
        BookingReturns(AppointmentResult<Appointment>.Ok(appointment));

        var result = await _service.BookEarliestAsync(Sample.Patient, "64b0000000000000000000c1");

        Assert.True(result.Succeeded);
        Assert.Same(appointment, result.Value);
        await _appointments.Received(1).BookAsync(Sample.Patient, "64b0000000000000000000c1", null);
    }

    [Theory]
    [InlineData(AppointmentOutcome.SlotUnavailable), InlineData(AppointmentOutcome.SlotInPast)]
    public async Task Book_earliest_says_the_slot_has_just_gone(AppointmentOutcome outcome)
    {
        BookingReturns(AppointmentResult<Appointment>.Fail(outcome, "F2 message"));
        var result = await _service.BookEarliestAsync(Sample.Patient, "64b0000000000000000000c1");
        Assert.Equal(outcome, result.Outcome);
        Assert.Equal(DoctorSearchService.SlotGoneMessage, result.Message);
        await _appointments.Received(1).BookAsync(Arg.Any<RecordActor>(), Arg.Any<string>(), Arg.Any<string?>());
    }

    [Theory]
    [InlineData(AppointmentOutcome.PatientBlocked), InlineData(AppointmentOutcome.AlreadyBookedThatDay),
     InlineData(AppointmentOutcome.OverlappingBooking), InlineData(AppointmentOutcome.DoctorNotApproved),
     InlineData(AppointmentOutcome.DatabaseUnavailable)]
    public async Task Book_earliest_passes_other_F2_refusals_through_unchanged(AppointmentOutcome outcome)
    {
        BookingReturns(AppointmentResult<Appointment>.Fail(outcome, "F2 message"));
        var result = await _service.BookEarliestAsync(Sample.Patient, "64b0000000000000000000c1");
        Assert.Equal(outcome, result.Outcome);
        Assert.Equal("F2 message", result.Message);
    }
}
