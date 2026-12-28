using System.Globalization;
using System.Text;
using MediTrack.Web.Services;
using QuestPDF.Fluent;

namespace MediTrack.Web.Infrastructure;

/// <summary>F20 – the report as tables, used by the page, the CSV and the PDF, so all three show the same figures.</summary>
public record ReportTable(string Title, string[] Headers, IReadOnlyList<string[]> Rows);

public static class AnalyticsExport
{
    public static string Hour(int hour) => $"{hour:00}:00–{(hour + 1) % 24:00}:00";

    /// <summary>Text for the no-show rate, e.g. "12.5%".</summary>
    public static string Rate(decimal? rate) => rate is null ? "No finished visits" : (rate.Value * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%";

    public static IReadOnlyList<ReportTable> Tables(AnalyticsReport r) =>
    [
        new("Summary", ["Figure", "Value"],
        [
            ["Appointments", $"{r.TotalAppointments}"],
            ["Cancelled", $"{r.CancelledAppointments}"],
            ["Finished visits (completed or no-show)", $"{r.FinishedVisits}"],
            ["No-shows", $"{r.NoShows}"],
            ["No-show rate", Rate(r.NoShowRate)],
            ["Busiest hour", r.PeakHour is null ? "No appointments" : Hour(r.PeakHour.Value)]
        ]),
        new("Appointments by department", ["Department", "Hospital", "Appointments"],
            r.Departments.Select(d => new[] { d.DepartmentName ?? "No department", d.HospitalName ?? "", $"{d.Appointments}" }).ToList()),
        new("Appointments by starting hour", ["Hour", "Appointments"],
            r.Hours.Select(h => new[] { Hour(h.Hour), $"{h.Appointments}" }).ToList()),
        new("Most prescribed medicines", ["Medicine", "Generic name", "Prescriptions", "Units"],
            r.TopMedicines.Select(m => new[] { m.Name, m.GenericName, $"{m.Prescriptions}", $"{m.Units}" }).ToList())
    ];

    /// <summary>UTF-8 with a byte-order mark, so that Excel shows Bangla names correctly.</summary>
    public static byte[] ToCsv(AnalyticsReport report)
    {
        var csv = new StringBuilder();
        void Line(IEnumerable<string> cells) => csv.AppendJoin(',', cells.Select(CsvCell)).Append("\r\n");

        Line(["MediTrak report", $"{report.From:yyyy-MM-dd}", $"{report.To:yyyy-MM-dd}"]);
        foreach (var table in Tables(report))
        {
            csv.Append("\r\n");
            Line([table.Title]);
            Line(table.Headers);
            foreach (var row in table.Rows) Line(row);
        }
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv.ToString())];
    }

    /// <summary>
    /// Excel runs a cell starting with = + - or @ as a formula, and a medicine or department name could contain one.
    /// A leading apostrophe makes it plain text. Leading spaces and control characters are looked through, because Excel skips them.
    /// </summary>
    public static string CsvCell(string value)
    {
        var first = value.SkipWhile(c => char.IsWhiteSpace(c) || char.IsControl(c)).FirstOrDefault();
        if (first is '=' or '+' or '-' or '@') value = "'" + value;
        return value.IndexOfAny([',', '"', '\r', '\n']) >= 0 || value != value.Trim() ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }

    public static byte[] ToPdf(AnalyticsReport report) => PdfDefaults.Create(page =>
    {
        page.Header().PaddingBottom(12).Column(c =>
        {
            c.Item().Text("MediTrak report").FontSize(18).Bold();
            c.Item().Text($"{report.From:dd MMM yyyy} to {report.To:dd MMM yyyy}");
        });
        page.Content().Column(content =>
        {
            foreach (var table in Tables(report))
            {
                content.Item().PaddingTop(12).PaddingBottom(4).Text(table.Title).FontSize(13).Bold();
                if (table.Rows.Count == 0)
                {
                    content.Item().Text("Nothing in this period.");
                    continue;
                }
                content.Item().Table(t =>
                {
                    t.ColumnsDefinition(c => { foreach (var _ in table.Headers) c.RelativeColumn(); });
                    t.Header(h => { foreach (var header in table.Headers) h.Cell().BorderBottom(1).PaddingVertical(3).Text(header).Bold(); });
                    foreach (var cell in table.Rows.SelectMany(r => r)) t.Cell().PaddingVertical(3).PaddingRight(4).Text(cell);
                });
            }
        });
        page.Footer().AlignCenter().Text(t => { t.Span("Page "); t.CurrentPageNumber(); });
    });
}
