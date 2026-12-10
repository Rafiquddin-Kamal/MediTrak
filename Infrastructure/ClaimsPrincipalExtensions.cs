using System.Security.Claims;
using MediTrack.Web.Models;
using MediTrack.Web.Services;

namespace MediTrack.Web.Infrastructure;

public static class ClaimsPrincipalExtensions
{
    /// <summary>Builds the RecordActor from the claims AccountController puts in the login cookie.</summary>
    public static RecordActor ToRecordActor(this ClaimsPrincipal user)
    {
        var id = user.FindFirstValue(ClaimTypes.NameIdentifier)
                 ?? throw new InvalidOperationException("The signed-in user has no id claim.");
        var name = user.FindFirstValue(ClaimTypes.Name) ?? "Unknown user";
        var role = Enum.TryParse<Role>(user.FindFirstValue(ClaimTypes.Role), out var parsed)
            ? parsed
            : throw new InvalidOperationException("The signed-in user has no valid role claim.");

        return new RecordActor(id, name, role);
    }
}
