using System.Security.Claims;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;

namespace MediTrack.Web.Controllers;

/// <summary>
/// Coordinates the login flow: validates input, calls AuthService, signs the user in,
/// and picks the view. No database or password logic lives here.
/// </summary>
public class AccountController : Controller
{
    private readonly IAuthService _auth;
    private readonly IProfileService _profiles;
    private readonly IUserRepository _users;

    public AccountController(IAuthService auth, IProfileService profiles, IUserRepository users)
    {
        _auth = auth;
        _profiles = profiles;
        _users = users;
    }

    // GET /Account/Login
    [HttpGet]
    [AllowAnonymous]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
            return RedirectToAction("Index", "Home");

        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    // GET /Account/Register
    [HttpGet]
    [AllowAnonymous]
    public IActionResult Register()
    {
        if (User.Identity?.IsAuthenticated == true)
            return RedirectToAction("Index", "Home");

        return View(new RegisterViewModel());
    }

    // POST /Account/Register
    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model)
    {
        if (User.Identity?.IsAuthenticated == true)
            return RedirectToAction("Index", "Home");

        if (!ModelState.IsValid)
            return View(model);

        if (await _auth.EmailExistsAsync(model.Email))
        {
            ModelState.AddModelError(
                nameof(model.Email),
                "An account with this email already exists.");

            return View(model);
        }

        var patient = await _auth.CreateUserAsync(
            model.Name,
            model.Email,
            model.Password,
            Role.Patient);

        // Keep the profile ID identical to users._id so existing F8 records remain linked.
        await _profiles.EnsurePatientProfileAsync(patient.Id!);

        TempData["RegistrationSuccess"] =
            "Your account has been created. Please sign in.";

        return RedirectToAction(nameof(Login));
    }


    // POST /Account/Login
    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (!ModelState.IsValid)
            return View(model);

        var result = await _auth.ValidateCredentialsAsync(model.Email, model.Password);

        switch (result.Status)
        {
            case LoginStatus.InvalidCredentials:
                ModelState.AddModelError(string.Empty, "Invalid email or password.");
                return View(model);

            case LoginStatus.Inactive:
                ModelState.AddModelError(string.Empty, "This account is inactive. Please contact the administrator.");
                return View(model);

            case LoginStatus.LockedOut:
                var minutes = result.LockoutEndUtc.HasValue
                    ? Math.Max(1, (int)Math.Ceiling((result.LockoutEndUtc.Value - DateTime.UtcNow).TotalMinutes))
                    : (int)AuthService.LockoutDuration.TotalMinutes;
                ModelState.AddModelError(string.Empty,
                    $"Too many failed attempts. Try again in {minutes} minute(s).");
                return View(model);
        }

        var user = result.User!;
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id!),
            new(ClaimTypes.Name, user.Name),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Role, user.Role.ToString())
        };

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        var properties = new AuthenticationProperties
        {
            IsPersistent = model.RememberMe,
            ExpiresUtc = model.RememberMe ? DateTimeOffset.UtcNow.AddDays(7) : null
        };

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity),
            properties);

        // Only redirect to local URLs (prevents open-redirect attacks). Signing out with an expired session
        // sends the user here with the logout address, which is POST-only, so that one goes to the dashboard.
        if (!string.IsNullOrEmpty(model.ReturnUrl) && Url.IsLocalUrl(model.ReturnUrl) && !IsLogoutUrl(model.ReturnUrl))
            return LocalRedirect(model.ReturnUrl);

        return RedirectToAction("Index", "Home");
    }


    // GET /Account/EditProfile
    [HttpGet]
    [Authorize(Roles = nameof(Role.Patient))]
    public async Task<IActionResult> EditProfile()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Challenge();
        var user = await _users.GetByIdAsync(userId);
        var profile = await _profiles.GetPatientProfileAsync(userId);
        if (user is null || profile is null) return NotFound();

        return View(new PatientProfileEditViewModel
        {
            Name = user.Name,
            Email = user.Email,
            Phone = profile.Phone,
            DateOfBirth = profile.DateOfBirth,
            Address = profile.Address
        });
    }

    // POST /Account/EditProfile
    [HttpPost]
    [Authorize(Roles = nameof(Role.Patient))]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditProfile(PatientProfileEditViewModel model)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Challenge();
        var user = await _users.GetByIdAsync(userId);
        if (user is null) return NotFound();
        model.Email = user.Email;

        if (model.DateOfBirth.HasValue && model.DateOfBirth.Value.Date > DateTime.UtcNow.Date)
            ModelState.AddModelError(nameof(model.DateOfBirth), "Date of birth cannot be in the future.");
        if (!ModelState.IsValid) return View(model);

        var saved = await _profiles.UpdatePatientProfileAsync(
            userId, model.Name, model.Phone, model.DateOfBirth, model.Address);
        if (!saved)
        {
            ModelState.AddModelError(string.Empty, "Your profile could not be updated. Please refresh and try again.");
            return View(model);
        }

        // Refresh the name claim so the updated name appears immediately in the dashboard and top bar.
        var authResult = await HttpContext.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        var claims = User.Claims.Where(c => c.Type != ClaimTypes.Name).ToList();
        claims.Add(new Claim(ClaimTypes.Name, model.Name.Trim()));
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)),
            authResult.Properties ?? new AuthenticationProperties());

        TempData["StatusMessage"] = "Your profile has been updated.";
        return RedirectToAction("Index", "Home");
    }


    // POST /Account/Logout
    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Login));
    }

    private bool IsLogoutUrl(string url) =>
        string.Equals(url.Split('?', '#')[0].TrimEnd('/'), Url.Action(nameof(Logout)), StringComparison.OrdinalIgnoreCase);
}
