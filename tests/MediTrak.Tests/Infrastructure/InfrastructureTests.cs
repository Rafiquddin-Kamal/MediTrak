using System.Security.Claims;
using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Services;

namespace MediTrack.Tests.Infrastructure;

public class ClinicTimeTests
{
    private readonly ClinicTime _clinic = new("Asia/Dhaka");

    [Fact]
    public void ToLocal_adds_six_hours() => Assert.Equal(new DateTime(2026, 3, 10, 16, 0, 0), _clinic.ToLocal(Sample.Now));

    [Fact]
    public void ToUtc_reverses_ToLocal()
    {
        var utc = _clinic.ToUtc(_clinic.ToLocal(Sample.Now));
        Assert.Equal(Sample.Now, utc);
        Assert.Equal(DateTimeKind.Utc, utc.Kind);
    }

    [Fact]
    public void Format_shows_local_date_and_time() =>
        Assert.Matches("^10 Mar 2026, 4:00 [AaPp][Mm]$", _clinic.Format(Sample.Now));

    [Fact]
    public void FormatDate_uses_the_local_day() =>
        Assert.Equal("11 Mar 2026", _clinic.FormatDate(new DateTime(2026, 3, 10, 20, 0, 0, DateTimeKind.Utc)));

    [Fact]
    public void NowLocal_is_the_current_clinic_time() =>
        Assert.Equal(DateTime.UtcNow.AddHours(6), _clinic.NowLocal, TimeSpan.FromSeconds(5));

    [Fact]
    public void Unknown_zone_falls_back_to_dhaka() =>
        Assert.Equal(TimeSpan.FromHours(6), new ClinicTime("No/Such_Zone").Zone.BaseUtcOffset);
}

public class ToRecordActorTests
{
    private static ClaimsPrincipal With(params Claim[] claims) => new(new ClaimsIdentity(claims, "test"));

    [Fact]
    public void Reads_id_name_and_role() => Assert.Equal(Sample.Doctor, Sample.Principal(Sample.Doctor).ToRecordActor());

    [Fact]
    public void Missing_name_is_unknown_user() =>
        Assert.Equal(new RecordActor("1", "Unknown user", Role.Doctor),
            With(new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(ClaimTypes.Role, "Doctor")).ToRecordActor());

    [Fact]
    public void Missing_id_throws() =>
        Assert.Throws<InvalidOperationException>(() => With(new Claim(ClaimTypes.Role, "Doctor")).ToRecordActor());

    [Theory]
    [InlineData("Wizard"), InlineData("")]
    public void Invalid_role_throws(string role) =>
        Assert.Throws<InvalidOperationException>(() => With(new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(ClaimTypes.Role, role)).ToRecordActor());
}
