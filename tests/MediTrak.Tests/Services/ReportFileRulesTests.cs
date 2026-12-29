using MediTrack.Web.Services;

namespace MediTrack.Tests.Services;

/// <summary>F9 – which uploaded files are accepted.</summary>
public class ReportFileRulesTests
{
    public static readonly byte[] Pdf = "%PDF-1.7 test"u8.ToArray();
    private static readonly byte[] Jpg = [0xFF, 0xD8, 0xFF, 0xE0, 1];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1];
    private static readonly byte[] Exe = "MZ\u0090 program"u8.ToArray();

    private static Task<RecordResult<CheckedReport>> Check(string name, byte[] content, long? announced = null) =>
        ReportFileRules.CheckAsync(new ReportUpload(name, announced ?? content.Length, new MemoryStream(content)));

    [Fact]
    public async Task Real_files_are_accepted_and_typed_by_content()
    {
        foreach (var (name, content, type) in new[] { ("a.pdf", Pdf, "application/pdf"), ("a.JPG", Jpg, "image/jpeg"), ("a.jpeg", Jpg, "image/jpeg"), ("a.png", Png, "image/png") })
        {
            var result = await Check(name, content);
            Assert.True(result.Succeeded, result.Message);
            Assert.Equal(type, result.Value!.ContentType);
            Assert.Equal(content, result.Value.Content);
        }
    }

    [Fact]
    public async Task Renamed_wrong_or_missing_files_are_refused()
    {
        foreach (var (name, content) in new[] { ("virus.pdf", Exe), ("virus.png", Exe), ("a.pdf", Png), ("a.png", Jpg), ("a.exe", Pdf), ("a.pdf.exe", Pdf), ("a.svg", Pdf), ("pdf", Pdf), ("a.pdf", "%PDF"u8.ToArray()), ("a.pdf", Array.Empty<byte>()) })
            Assert.Equal(RecordOutcome.Invalid, (await Check(name, content)).Outcome);
        Assert.Equal(RecordOutcome.Invalid, (await ReportFileRules.CheckAsync(null)).Outcome);
    }

    [Theory]
    [InlineData(0, true), InlineData(1, false)]
    public async Task Exactly_5_MB_is_the_limit(int extra, bool accepted)
    {
        var content = new byte[ReportFileRules.MaxBytes + extra];
        Pdf.CopyTo(content, 0);
        Assert.Equal(accepted, (await Check("a.pdf", content)).Succeeded);
        // A false length does not help.
        Assert.False((await Check("a.pdf", content, announced: 100)).Succeeded);
    }

    [Theory]
    [InlineData("C:\\Users\\me\\cbc.pdf", "cbc.pdf")]
    [InlineData("../../etc/cbc.pdf", "cbc.pdf")]
    [InlineData("a\r\nb\"<c>.PDF", "abc.pdf")]
    [InlineData(".pdf", "report.pdf")]
    [InlineData("রিপোর্ট.pdf", "রিপোর্ট.pdf")]
    public async Task The_stored_name_is_clean(string name, string expected) =>
        Assert.Equal(expected, (await Check(name, Pdf)).Value!.Name);

    [Fact]
    public async Task A_long_name_is_cut_without_splitting_a_character()
    {
        var name = (await Check(new string('a', 95) + "😀😀.pdf", Pdf)).Value!.Name;
        Assert.Equal(new string('a', 95) + ".pdf", name);
    }
}
