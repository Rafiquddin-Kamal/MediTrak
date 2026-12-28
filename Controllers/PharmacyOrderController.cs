using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediTrack.Web.Controllers;

/// <summary>F19 – filling prescriptions and following orders. The code is only ever posted, so it stays out of URLs and logs.</summary>
[Authorize]
public sealed class PharmacyOrderController : Controller
{
    private readonly IPharmacyOrderService _orders;
    private readonly ClinicTime _clinicTime;

    public PharmacyOrderController(IPharmacyOrderService orders, ClinicTime clinicTime)
    {
        _orders = orders;
        _clinicTime = clinicTime;
    }

    // GET /PharmacyOrder – the pharmacist's code form and order list
    [HttpGet, Authorize(Roles = "Pharmacist")]
    public async Task<IActionResult> Index()
    {
        var result = await _orders.GetOrdersAsync(User.ToRecordActor());
        return result.Succeeded
            ? View(new OrderListViewModel(result.Value!.Pharmacy.Name, result.Value.Orders.Select(ToRow).ToList()))
            : this.PharmacyProblem(result);
    }

    // GET /PharmacyOrder/Mine – the patient's own orders
    [HttpGet, Authorize(Roles = "Patient")]
    public async Task<IActionResult> Mine()
    {
        var result = await _orders.GetMineAsync(User.ToRecordActor());
        return result.Succeeded ? View(result.Value!.Select(ToRow).ToList()) : this.PharmacyProblem(result);
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Pharmacist")]
    public Task<IActionResult> Verify(string? code) => ShowFillAsync(new FillFormViewModel { Code = code ?? string.Empty });

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Pharmacist")]
    public async Task<IActionResult> Fill(FillFormViewModel model)
    {
        if (!ModelState.IsValid)
        {
            ModelState.Clear();
            ModelState.AddModelError(string.Empty, "Enter whole numbers for the quantities.");
            return await ShowFillAsync(model);
        }

        var result = await _orders.FillAsync(User.ToRecordActor(), model.Code, model.Lines
            .Select(l => new FillLine(l.PrescribedMedicineId, l.MedicineId ?? "", l.Quantity ?? 0)).ToList());
        if (result.Succeeded)
        {
            TempData["StatusMessage"] = $"Order for {result.Value!.PatientName} saved and stock updated.";
            return RedirectToAction(nameof(Index));
        }
        if (result.Outcome is PharmacyOutcome.AccessDenied or PharmacyOutcome.NotAssigned or PharmacyOutcome.DatabaseUnavailable)
            return this.PharmacyProblem(result);

        // Shown again with the current stock and open quantities.
        ModelState.Clear();
        ModelState.AddModelError(string.Empty, result.Message!);
        return await ShowFillAsync(model);
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Pharmacist")]
    public async Task<IActionResult> SetStatus(string id, PharmacyOrderStatus status)
    {
        // An unknown status binds as an error; without this check it would be treated as the first one.
        if (!ModelState.IsValid) return BadRequest();
        var result = await _orders.SetStatusAsync(User.ToRecordActor(), id, status);
        if (result.Outcome is PharmacyOutcome.AccessDenied or PharmacyOutcome.NotAssigned or PharmacyOutcome.DatabaseUnavailable)
            return this.PharmacyProblem(result);
        TempData[result.Succeeded ? "StatusMessage" : "ErrorMessage"] = result.Succeeded ? $"Order for {result.Value!.PatientName}: {status}." : result.Message;
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> ShowFillAsync(FillFormViewModel model)
    {
        var verified = await _orders.VerifyAsync(User.ToRecordActor(), model.Code);
        if (!verified.Succeeded)
        {
            if (verified.Outcome is PharmacyOutcome.AccessDenied or PharmacyOutcome.NotAssigned) return this.PharmacyProblem(verified);
            TempData["ErrorMessage"] = verified.Message;
            return RedirectToAction(nameof(Index));
        }

        model.Overview = verified.Value;
        var entered = model.Lines.Where(l => l.PrescribedMedicineId.Length > 0).DistinctBy(l => l.PrescribedMedicineId).ToDictionary(l => l.PrescribedMedicineId);
        model.Lines = verified.Value!.Items.Select(i => entered.GetValueOrDefault(i.Item.MedicineId) ?? new FillLineForm
        {
            PrescribedMedicineId = i.Item.MedicineId,
            MedicineId = i.Options.FirstOrDefault()?.MedicineId,
            Quantity = Math.Min(i.Item.Remaining, i.Options.FirstOrDefault()?.Available ?? 0)
        }).ToList();
        return View("Fill", model);
    }

    private OrderRow ToRow(PharmacyOrder o) => new(o.Id!, _clinicTime.Format(o.CreatedAt), o.PatientName, o.PharmacyName, o.Status, o.Items);
}
