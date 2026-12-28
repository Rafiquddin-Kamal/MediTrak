using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MediTrack.Web.Infrastructure;

/// <summary>Settings shared by the PDFs of F17 and F20.</summary>
public static class PdfDefaults
{
    /// <summary>Fonts with Bangla letters: Windows has the first, Linux servers usually one of the others.</summary>
    private static readonly string[] BanglaFonts = ["Nirmala UI", "Noto Sans Bengali", "Lohit Bengali", "Vrinda"];

    private static readonly string[] Fonts;

    static PdfDefaults()
    {
        QuestPDF.Settings.License = LicenseType.Community;   // free for individuals and small organisations
        // A letter no font has is printed as an empty box. Without this, one unusual name would stop the whole PDF.
        QuestPDF.Settings.ThrowOnMissingTextGlyphs = false;
        QuestPDF.Settings.UseSystemFonts = true;
        var installed = FontManager.GetSystemFonts().Select(f => f.FamilyName).ToHashSet();
        Fonts = ["Lato", .. BanglaFonts.Where(installed.Contains)];
    }

    /// <summary>Creates an A4 document. Calling this first runs the settings above, before QuestPDF needs them.</summary>
    public static byte[] Create(Action<PageDescriptor> content) => Document.Create(document => document.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(t => t.FontSize(10).FontFamily(Fonts));
        content(page);
    })).GeneratePdf();
}
