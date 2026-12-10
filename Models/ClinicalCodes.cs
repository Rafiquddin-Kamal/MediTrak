using System.Text.RegularExpressions;

namespace MediTrack.Web.Models;

/// <summary>Shared rules for clinical codes, used by both ViewModels (form validation) and Services (business validation).</summary>
public static class ClinicalCodes
{
    /// <summary>
    /// ICD-10 code: a letter (not U), two characters, then optionally a dot and 1–4 more, e.g. J06.9, E11, S52.501.
    /// Case-insensitive here; codes are stored upper-case.
    /// </summary>
    public const string Icd10Pattern = @"^[A-Ta-tV-Zv-z][0-9][0-9ABab](\.[0-9A-Ta-tV-Zv-z]{1,4})?$";

    private static readonly Regex Icd10Regex = new(Icd10Pattern, RegexOptions.Compiled);

    public static bool IsValidIcd10(string? code) =>
        !string.IsNullOrWhiteSpace(code) && Icd10Regex.IsMatch(code.Trim());

    public static string NormalizeIcd10(string code) => code.Trim().ToUpperInvariant();
}
