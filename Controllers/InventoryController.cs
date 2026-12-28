using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace MediTrack.Web.Controllers;

/// <summary>F15 – a pharmacist's own stock. The pharmacy is never taken from the request: IInventoryService looks it up.</summary>
[Authorize(Roles = "Pharmacist")]
public sealed class InventoryController : Controller
{
    private readonly IInventoryService _inventory;
    private readonly IMedicineCatalogService _catalog;

    public InventoryController(IInventoryService inventory, IMedicineCatalogService catalog)
    {
        _inventory = inventory;
        _catalog = catalog;
    }

    // GET /Inventory
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var result = await _inventory.GetOverviewAsync(User.ToRecordActor());
        if (!result.Succeeded) return this.PharmacyProblem(result);

        return View(new StockViewModel
        {
            PharmacyName = result.Value!.Pharmacy.Name,
            Rows = result.Value.Lines.Select(l => new StockRow(
                l.Medicine.Id!, $"{l.Medicine.BrandName} {l.Medicine.Strength}", $"{l.Medicine.GenericName} · {l.Medicine.Form}",
                l.UsableQuantity, l.ExpiredQuantity, l.LowStockThreshold, l.IsLow,
                l.Batches.Select(b => new BatchRow(b.Batch.Id!, b.Batch.BatchNumber, b.Batch.Quantity,
                    b.Batch.ExpiryDate.ToString("dd MMM yyyy"), b.IsExpired)).ToList())).ToList()
        });
    }

    // GET /Inventory/AddBatch?medicineId=...
    [HttpGet]
    public async Task<IActionResult> AddBatch(string? medicineId) =>
        await BatchForm(new BatchFormViewModel { MedicineId = medicineId ?? string.Empty });

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> AddBatch(BatchFormViewModel model)
    {
        if (!ModelState.IsValid) return await BatchForm(model);

        var result = await _inventory.AddBatchAsync(User.ToRecordActor(),
            new BatchInput(model.MedicineId, model.BatchNumber, model.Quantity!.Value, model.ExpiryDate!.Value));
        if (result.Outcome is PharmacyOutcome.NotAssigned or PharmacyOutcome.AccessDenied) return this.PharmacyProblem(result);
        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.Message!);
            return await BatchForm(model);
        }
        TempData["StatusMessage"] = $"Batch {result.Value!.BatchNumber} added.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Dispense(string id, [BindRequired] int quantity) =>
        !ModelState.IsValid ? BadNumber() : Done(await _inventory.DispenseAsync(User.ToRecordActor(), id, quantity), b => $"Dispensed {quantity} from batch {b.BatchNumber}. {b.Quantity} left.");

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Adjust(string id, [BindRequired] int expectedQuantity, [BindRequired] int newQuantity) =>
        !ModelState.IsValid ? BadNumber() : Done(await _inventory.AdjustQuantityAsync(User.ToRecordActor(), id, expectedQuantity, newQuantity), b => $"Batch {b.BatchNumber} now holds {b.Quantity}.");

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetThreshold(string medicineId, [BindRequired] int threshold) =>
        !ModelState.IsValid ? BadNumber() : Done(await _inventory.SetLowStockThresholdAsync(User.ToRecordActor(), medicineId, threshold), t => $"Low-stock limit set to {t}.");

    /// <summary>Shows the outcome on the stock page, where the pharmacist sees the current quantities.</summary>
    private IActionResult Done<T>(PharmacyResult<T> result, Func<T, string> message)
    {
        if (result.Outcome is PharmacyOutcome.NotAssigned or PharmacyOutcome.AccessDenied) return this.PharmacyProblem(result);
        if (result.Succeeded) TempData["StatusMessage"] = message(result.Value!);
        else TempData["ErrorMessage"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>A missing or non-numeric value would otherwise arrive as 0, which is a valid quantity and limit.</summary>
    private IActionResult BadNumber()
    {
        TempData["ErrorMessage"] = "Enter a whole number.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> BatchForm(BatchFormViewModel model)
    {
        var medicines = await _catalog.SearchAsync(User.ToRecordActor(), null);
        if (!medicines.Succeeded) return this.PharmacyProblem(medicines);
        model.Medicines = medicines.Value!;
        return View("AddBatch", model);
    }
}
