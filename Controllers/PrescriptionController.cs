using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Models.ViewModels;
using MediTrack.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediTrack.Web.Controllers;

/// <summary>F17 – writing, editing and viewing prescriptions; shows the F18 alerts. Rules are in IPrescriptionService.</summary>
[Authorize(Roles = "Doctor,Patient")]
public sealed class PrescriptionController : Controller
{
    private readonly IPrescriptionService _prescriptions;
    private readonly IPrescriptionPdf _pdf;
    private readonly ClinicTime _clinicTime;

    public PrescriptionController(IPrescriptionService prescriptions, IPrescriptionPdf pdf, ClinicTime clinicTime)
    {
        _prescriptions = prescriptions;
        _pdf = pdf;
        _clinicTime = clinicTime;
    }

    // GET /Prescription – the patient's own list
    [HttpGet, Authorize(Roles = "Patient")]
    public async Task<IActionResult> Index()
    {
        var result = await _prescriptions.GetMineAsync(User.ToRecordActor());
        if (!result.Succeeded) return this.PharmacyProblem(result);
        return View(result.Value!.Select(p => new PrescriptionListRow(p.Id!, _clinicTime.FormatDate(p.CreatedAt), p.DoctorName,
            string.Join(", ", p.Items.Select(i => i.DisplayName)), p.FillStatus)).ToList());
    }

    // GET /Prescription/ForVisit?encounterId=... – opens it, or the form if the treating doctor has not written it yet
    [HttpGet]
    public async Task<IActionResult> ForVisit(string encounterId)
    {
        var actor = User.ToRecordActor();
        var result = await _prescriptions.GetForVisitAsync(actor, encounterId);
        if (result.Succeeded) return RedirectToAction(nameof(Details), new { id = result.Value!.Id });
        return result.Outcome == PharmacyOutcome.NotFound && actor.Role == Role.Doctor
            ? RedirectToAction(nameof(Create), new { encounterId })
            : this.PharmacyProblem(result);
    }

    [HttpGet]
    public async Task<IActionResult> Details(string id)
    {
        var actor = User.ToRecordActor();
        var result = await _prescriptions.GetAsync(actor, id);
        if (!result.Succeeded) return this.PharmacyProblem(result);
        var p = result.Value!.Prescription;
        return View(new PrescriptionDetailsViewModel
        {
            Prescription = p,
            CreatedAt = _clinicTime.Format(p.CreatedAt),
            CanEdit = actor.Role == Role.Doctor && p.CanBeEditedBy(actor.Id),
            Versions = result.Value.Versions.Select(v => new PrescriptionVersionRow(v.Id!, v.Version, _clinicTime.Format(v.CreatedAt), v.IsLatest, v.Id == p.Id)).ToList()
        });
    }

    [HttpGet]
    public async Task<IActionResult> Pdf(string id)
    {
        var result = await _prescriptions.GetAsync(User.ToRecordActor(), id);
        if (!result.Succeeded) return this.PharmacyProblem(result);
        var p = result.Value!.Prescription;
        return File(_pdf.Create(p), "application/pdf", $"prescription-{p.CreatedAt:yyyyMMdd}-v{p.Version}.pdf");
    }

    [HttpGet, Authorize(Roles = "Doctor")]
    public async Task<IActionResult> Create(string encounterId)
    {
        var draft = await _prescriptions.GetNewDraftAsync(User.ToRecordActor(), encounterId);
        return draft.Succeeded ? ShowForm(new PrescriptionFormViewModel(), draft.Value!) : this.PharmacyProblem(draft);
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Doctor")]
    public async Task<IActionResult> Create(PrescriptionFormViewModel model)
    {
        model.Id = null;
        var actor = User.ToRecordActor();
        return await SaveAsync(model,
            items => _prescriptions.CreateAsync(actor, model.EncounterId, items, model.AcknowledgedAlerts),
            () => _prescriptions.GetNewDraftAsync(actor, model.EncounterId));
    }

    [HttpGet, Authorize(Roles = "Doctor")]
    public async Task<IActionResult> Edit(string id)
    {
        var draft = await _prescriptions.GetEditDraftAsync(User.ToRecordActor(), id);
        if (!draft.Succeeded) return this.PharmacyProblem(draft);
        return ShowForm(new PrescriptionFormViewModel
        {
            Id = id,
            Items = draft.Value!.Current!.Items.Select(i => new PrescriptionItemForm
            {
                MedicineId = i.MedicineId, Dosage = i.Dosage, Frequency = i.Frequency,
                DurationDays = i.DurationDays, Quantity = i.Quantity, Instructions = i.Instructions
            }).ToList()
        }, draft.Value);
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Doctor")]
    public async Task<IActionResult> Edit(string id, PrescriptionFormViewModel model)
    {
        model.Id = id;
        var actor = User.ToRecordActor();
        return await SaveAsync(model,
            items => _prescriptions.EditAsync(actor, id, items, model.AcknowledgedAlerts),
            () => _prescriptions.GetEditDraftAsync(actor, id));
    }

    private async Task<IActionResult> SaveAsync(PrescriptionFormViewModel model,
        Func<IReadOnlyList<PrescriptionItemInput>, Task<PharmacyResult<PrescriptionSave>>> save,
        Func<Task<PharmacyResult<PrescriptionDraft>>> loadDraft)
    {
        if (ModelState.IsValid)
        {
            // Missing numbers become 0, which the service refuses with a clear message.
            var result = await save(model.Items.Where(i => !i.IsEmpty).Select(i => new PrescriptionItemInput(
                i.MedicineId ?? "", i.Dosage ?? "", i.Frequency ?? "", i.DurationDays ?? 0, i.Quantity ?? 0, i.Instructions)).ToList());
            if (result.Succeeded)
            {
                var saved = result.Value!.Prescription!;
                TempData["StatusMessage"] = saved.Version == 1 ? "Prescription saved." : $"Saved as version {saved.Version}. The previous verification code no longer works.";
                return RedirectToAction(nameof(Details), new { id = saved.Id });
            }
            if (result.Outcome is not (PharmacyOutcome.Invalid or PharmacyOutcome.NeedsAcknowledgement)) return this.PharmacyProblem(result);
            ModelState.AddModelError(string.Empty, result.Message!);
            model.Alerts = result.Value?.Alerts ?? [];
        }

        var draft = await loadDraft();
        return draft.Succeeded ? ShowForm(model, draft.Value!) : this.PharmacyProblem(draft);
    }

    private ViewResult ShowForm(PrescriptionFormViewModel model, PrescriptionDraft draft)
    {
        model.EncounterId = draft.Encounter.Id!;
        model.PatientName = draft.PatientName;
        model.Diagnosis = $"{draft.Encounter.DiagnosisDescription} ({draft.Encounter.DiagnosisCode})";
        model.NextVersion = (draft.Current?.Version ?? 0) + 1;
        model.Medicines = draft.Medicines;
        if (model.Items.Count == 0) model.Items.Add(new PrescriptionItemForm());
        return View("Form", model);
    }
}
