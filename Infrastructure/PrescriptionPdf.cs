using MediTrack.Web.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MediTrack.Web.Infrastructure;

public interface IPrescriptionPdf
{
    byte[] Create(Prescription prescription);
}

/// <summary>F17 – the printable prescription. Layout only: what may be downloaded, and by whom, is decided in PrescriptionService.</summary>
public sealed class PrescriptionPdf : IPrescriptionPdf
{
    private readonly ClinicTime _clinicTime;

    public PrescriptionPdf(ClinicTime clinicTime) => _clinicTime = clinicTime;

    public byte[] Create(Prescription p) => PdfDefaults.Create(page =>
    {
        page.Header().Column(c =>
        {
            c.Item().Row(row =>
            {
                row.RelativeItem().Text("MediTrak e-prescription").FontSize(18).Bold();
                row.ConstantItem(160).AlignRight().Column(code =>
                {
                    code.Item().AlignRight().Text("Verification code").FontSize(8);
                    code.Item().AlignRight().Text(p.VerificationCode).FontSize(14).Bold();
                });
            });
            if (!p.IsLatest)
                c.Item().PaddingTop(6).Background(Colors.Red.Lighten4).Padding(6)
                    .Text("REPLACED – a newer version exists. Pharmacies cannot fill this version.").Bold();
            c.Item().PaddingVertical(10).LineHorizontal(1);
            c.Item().Text($"Patient: {p.PatientName}");
            c.Item().Text($"Doctor: {p.DoctorName}");
            c.Item().Text($"Date: {_clinicTime.FormatDate(p.CreatedAt)}    Version: {p.Version}");
        });

        page.Content().PaddingTop(16).Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                c.ConstantColumn(20);
                c.RelativeColumn(4);
                c.RelativeColumn(2);
                c.RelativeColumn(2);
                c.RelativeColumn(1.4f);
                c.RelativeColumn(1.4f);
            });
            table.Header(h =>
            {
                foreach (var title in new[] { "#", "Medicine", "Dosage", "Frequency", "Duration", "Quantity" })
                    h.Cell().BorderBottom(1).PaddingVertical(4).Text(title).Bold();
            });
            foreach (var (item, index) in p.Items.Select((item, index) => (item, index)))
            {
                table.Cell().Element(Cell).Text($"{index + 1}");
                table.Cell().Element(Cell).Column(c =>
                {
                    c.Item().Text(item.DisplayName).Bold();
                    c.Item().Text($"{item.GenericName}, {item.Form}").FontSize(8);
                    if (item.Instructions is not null) c.Item().Text(item.Instructions).FontSize(8).Italic();
                });
                table.Cell().Element(Cell).Text(item.Dosage);
                table.Cell().Element(Cell).Text(item.Frequency);
                table.Cell().Element(Cell).Text(item.DurationDays == 1 ? "1 day" : $"{item.DurationDays} days");
                table.Cell().Element(Cell).Text($"{item.Quantity}");
            }
        });

        page.Footer().AlignCenter().Text("Show the verification code at the pharmacy. Keep it private.").FontSize(8);
    });

    private static IContainer Cell(IContainer container) =>
        container.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(6).PaddingRight(4);
}
