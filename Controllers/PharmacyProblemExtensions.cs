using MediTrack.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace MediTrack.Web.Controllers;

/// <summary>Shows a refused Module 3 request on the shared problem page with the matching HTTP status.</summary>
public static class PharmacyProblemExtensions
{
    public static IActionResult PharmacyProblem<T>(this Controller controller, PharmacyResult<T> result)
    {
        controller.Response.StatusCode = result.Outcome switch
        {
            PharmacyOutcome.NotFound => StatusCodes.Status404NotFound,
            PharmacyOutcome.AccessDenied or PharmacyOutcome.NotAssigned => StatusCodes.Status403Forbidden,
            PharmacyOutcome.DatabaseUnavailable => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status400BadRequest
        };
        controller.ViewData["BackController"] = "Home";
        controller.ViewData["BackLabel"] = "Back to dashboard";
        return controller.View("RecordProblem", result.Message);
    }
}
