namespace MediTrack.Web.Services;

/// <summary>A file as received. Neither the name nor the length is trusted.</summary>
public sealed record ReportUpload(string FileName, long Length, Stream Content);

/// <summary>A file that passed every check. ContentType follows from the content.</summary>
public sealed record CheckedReport(string Name, string ContentType, byte[] Content);

/// <summary>F9 – which files are accepted: PDF, JPG or PNG up to 5 MB, where the extension matches the actual content.</summary>
public static class ReportFileRules
{
    public const int MaxBytes = 5 * 1024 * 1024;
    public const int MaxNameLength = 100;
    public const string Accept = ".pdf,.jpg,.jpeg,.png";

    private static readonly (string[] Extensions, string ContentType, byte[] Signature)[] Types =
    [
        ([".pdf"], "application/pdf", "%PDF-"u8.ToArray()),
        ([".jpg", ".jpeg"], "image/jpeg", [0xFF, 0xD8, 0xFF]),
        ([".png"], "image/png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])
    ];

    public static async Task<RecordResult<CheckedReport>> CheckAsync(ReportUpload? upload)
    {
        if (upload is null) return Fail("Choose a file.");
        if (upload.Length > MaxBytes) return Fail(TooLarge);

        var extension = Path.GetExtension(upload.FileName).ToLowerInvariant();
        var type = Types.FirstOrDefault(t => t.Extensions.Contains(extension));
        if (type.Extensions is null) return Fail("Only PDF, JPG and PNG files are accepted.");

        // Reads at most one byte more than allowed, whatever length was announced.
        var buffer = new byte[Math.Clamp(upload.Length, 0, MaxBytes) + 1];
        var read = await upload.Content.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false);
        if (read == 0) return Fail("The file is empty.");
        if (read > upload.Length) return Fail(read > MaxBytes ? TooLarge : "The file could not be read. Try again.");
        var content = buffer[..read];
        if (!content.AsSpan().StartsWith(type.Signature))
            return Fail($"This is not a real {extension.TrimStart('.').ToUpperInvariant()} file. Save it as PDF, JPG or PNG and try again.");

        return RecordResult<CheckedReport>.Ok(new CheckedReport(CleanName(upload.FileName, extension), type.ContentType, content));
    }

    /// <summary>The last part of the name only, without control or path characters.</summary>
    private static string CleanName(string fileName, string extension)
    {
        var name = fileName.Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        name = new string(name[..^extension.Length].Where(c => !char.IsControl(c) && !"<>:\"|?*".Contains(c)).ToArray()).Trim(' ', '.');
        if (name.Length == 0) name = "report";
        name = name[..Math.Min(name.Length, MaxNameLength - extension.Length)];
        if (char.IsHighSurrogate(name[^1])) name = name[..^1];   // never store half a character
        return name + extension;
    }

    private const string TooLarge = "The file is larger than 5 MB.";
    private static RecordResult<CheckedReport> Fail(string message) => RecordResult<CheckedReport>.Fail(RecordOutcome.Invalid, message);
}
