using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using NSubstitute;

namespace MediTrack.Tests.Services;

public class AdminDoctorServiceTests
{
    [Fact]
    public async Task Creates_doctor_user_with_pending_profile_for_verification()
    {
        var auth = Substitute.For<IAuthService>();
        var profiles = Substitute.For<IDoctorProfileRepository>();
        var user = new User { Id = Sample.DoctorId, Name = "Dr. Test", Email = "doctor@test.local", Role = Role.Doctor };
        auth.CreateUserAsync("Dr. Test", "doctor@test.local", "Password123!", Role.Doctor).Returns(user);
        var clock = new FixedClock(Sample.Now);
        var service = new AdminDoctorService(auth, profiles, clock);
        var model = new AdminDoctorCreateViewModel
        {
            Name = "Dr. Test", Email = "doctor@test.local", Password = "Password123!",
            ConfirmPassword = "Password123!", Specialty = " Cardiology ",
            LicenceNumber = " BMDC-123 ", LicenceExpiryDate = Sample.Now.AddYears(1), ConsultationFee = 1500m
        };

        await service.CreateDoctorAsync(model);

        await auth.Received(1).CreateUserAsync("Dr. Test", "doctor@test.local", "Password123!", Role.Doctor);
        await profiles.Received(1).CreateAsync(Arg.Is<DoctorProfile>(p =>
            p.Id == Sample.DoctorId && p.Specialty == "Cardiology" &&
            p.LicenceNumber == "BMDC-123" && p.ConsultationFee == 1500m &&
            p.VerificationStatus == DoctorVerificationStatus.Pending &&
            p.LicenceExpiryDate == Sample.Now.AddYears(1).Date &&
            p.CreatedAt == Sample.Now));
    }

    [Fact]
    public async Task Rejects_existing_email_before_creating_user()
    {
        var auth = Substitute.For<IAuthService>();
        var profiles = Substitute.For<IDoctorProfileRepository>();
        auth.EmailExistsAsync("doctor@test.local").Returns(true);
        var service = new AdminDoctorService(auth, profiles, new FixedClock(Sample.Now));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateDoctorAsync(new AdminDoctorCreateViewModel { Email = "doctor@test.local" }));

        await auth.DidNotReceiveWithAnyArgs().CreateUserAsync(default!, default!, default!, default);
        await profiles.DidNotReceiveWithAnyArgs().CreateAsync(default!);
    }

    [Fact]
    public async Task Rejects_existing_medical_licence_before_creating_user()
    {
        var auth = Substitute.For<IAuthService>();
        var profiles = Substitute.For<IDoctorProfileRepository>();
        profiles.GetByLicenceNumberAsync("BMDC-123").Returns(new DoctorProfile { LicenceNumber = "BMDC-123" });
        var service = new AdminDoctorService(auth, profiles, new FixedClock(Sample.Now));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateDoctorAsync(new AdminDoctorCreateViewModel
            {
                Email = "doctor@test.local", LicenceNumber = " BMDC-123 "
            }));

        await auth.DidNotReceiveWithAnyArgs().CreateUserAsync(default!, default!, default!, default);
        await profiles.DidNotReceiveWithAnyArgs().CreateAsync(default!);
    }
}
