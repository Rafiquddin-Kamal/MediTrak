using MediTrack.Web.Controllers;
using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using NSubstitute;

namespace MediTrack.Tests.Controllers;

public class AccountControllerTests
{
    private readonly IAuthService _auth = Substitute.For<IAuthService>();
    private readonly AccountController _controller;

    public AccountControllerTests()
    {
        var services = Substitute.For<IServiceProvider>();
        services.GetService(typeof(IAuthenticationService)).Returns(Substitute.For<IAuthenticationService>());
        var url = Substitute.For<IUrlHelper>();
        url.IsLocalUrl(Arg.Any<string?>()).Returns(call => call.Arg<string?>()?.StartsWith('/') == true);
        url.Action(Arg.Is<UrlActionContext>(c => c.Action == "Logout")).Returns("/Account/Logout");

        _controller = new AccountController(_auth, Substitute.For<IProfileService>(), Substitute.For<IUserRepository>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = services } },
            Url = url
        };
        _auth.ValidateCredentialsAsync(default!, default!).ReturnsForAnyArgs(new LoginResult(LoginStatus.Success,
            new User { Id = "64b000000000000000000001", Name = "Test", Email = "test@example.com", Role = Role.Patient }));
    }

    [Theory]
    [InlineData("/Account/Logout")]
    [InlineData("/account/logout/")]
    [InlineData("/Account/Logout?x=1")]
    [InlineData("https://evil.example/")]
    [InlineData(null)]
    public async Task Login_goes_to_the_dashboard_when_the_return_address_cannot_be_used(string? returnUrl)
    {
        var redirect = Assert.IsType<RedirectToActionResult>(await _controller.Login(new LoginViewModel { ReturnUrl = returnUrl }));
        Assert.Equal(("Index", "Home"), (redirect.ActionName, redirect.ControllerName));
    }

    [Fact]
    public async Task Login_still_returns_to_the_page_the_user_asked_for()
    {
        var redirect = Assert.IsType<LocalRedirectResult>(await _controller.Login(new LoginViewModel { ReturnUrl = "/Notification" }));
        Assert.Equal("/Notification", redirect.Url);
    }
}
