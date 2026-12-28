using MediTrack.Web.Infrastructure;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediTrack.Web.Controllers;

/// <summary>F16 – which pharmacies can fill a prescription.</summary>
[Authorize(Roles = "Patient,Doctor")]
public sealed class PharmacyMatchingController : Controller
{
    private readonly IPharmacyMatchingService _matching;

    public PharmacyMatchingController(IPharmacyMatchingService matching) => _matching = matching;

    // GET /PharmacyMatching?prescriptionId=...
    [HttpGet]
    public async Task<IActionResult> Index(string prescriptionId)
    {
        var result = await _matching.FindAsync(User.ToRecordActor(), prescriptionId);
        return result.Succeeded ? View(result.Value) : this.PharmacyProblem(result);
    }
}
