using System.IO.Compression;
using System.Text;
using System.Xml;

namespace BunonBrain.Application.ExcelAi.Upload;

/// <summary>
/// The first gate for an uploaded file, before any parser sees it: the name's
/// extension, the real type from the first bytes (they must agree), macros,
/// password protection, and for .xlsx the zip container (entry count, sizes,
/// compression ratio: zip bombs) and every XML part's prolog (no DTD, so no
/// entity expansion or external entities). Pure; throws
/// <see cref="UploadRejectedException"/>.
/// </summary>
public static class FileGuard
{
    public const string Xlsx = "xlsx";
    public const string Csv = "csv";

    /// <summary>Content types the browser must send when uploading (and the bucket accepts).</summary>
    public static readonly IReadOnlyDictionary<string, string> MimeTypes = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [Xlsx] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        [Csv] = "text/csv",
    };

    // Zip container limits (server protection). A 25 MB workbook rarely expands past ~300 MB.
    public const int MaxZipEntries = 5_000;
    public const long MaxUncompressedBytes = 400L * 1024 * 1024;
    public const long RatioCheckFromBytes = 1L * 1024 * 1024;
    public const int MaxCompressionRatio = 200;
    public const int MaxFileNameLength = 200;

    private static readonly string[] MacroExtensions = { "xlsm", "xlsb", "xltm", "xlam", "xla" };
    private static readonly string[] LegacyExtensions = { "xls", "xlt" };
    private static readonly byte[] Zip = { 0x50, 0x4B, 0x03, 0x04 };
    private static readonly byte[] Ole = { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 };

    /// <summary>
    /// The file name to keep (no folders, control characters removed, at most
    /// <see cref="MaxFileNameLength"/> characters) and its kind (<c>xlsx</c> or <c>csv</c>).
    /// </summary>
    public static (string Name, string Kind) CheckName(string? fileName)
    {
        var name = (fileName ?? "").Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        name = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (name.Length == 0) throw new UploadRejectedException(RejectCodes.UnsupportedType, "The file has no name.");
        if (name.Length > MaxFileNameLength)
        {
            var dot = name.LastIndexOf('.');
            var ext = dot > 0 && name.Length - dot <= 10 ? name[dot..] : "";
            name = name[..(MaxFileNameLength - ext.Length)] + ext;
        }
        var e = Extension(name);
        if (e == Xlsx || e == Csv) return (name, e);
        if (MacroExtensions.Contains(e))
            throw new UploadRejectedException(RejectCodes.MacroEnabled, "Macro-enabled and binary workbooks are not accepted. Save the sheet as .xlsx (Excel Workbook) and upload that.");
        if (LegacyExtensions.Contains(e))
            throw new UploadRejectedException(RejectCodes.LegacyXls, "Old .xls workbooks are not accepted. Open the file in Excel and save it as .xlsx.");
        throw new UploadRejectedException(RejectCodes.UnsupportedType, "Only .xlsx and .csv files can be analysed.");
    }

    public static string Extension(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot < 0 ? "" : name[(dot + 1)..].ToLowerInvariant();
    }

    /// <summary>Checks the bytes against the kind the name says. Returns the kind.</summary>
    public static string Inspect(string fileName, byte[] content, long maxBytes)
    {
        var (_, kind) = CheckName(fileName);
        if (content.Length == 0) throw new UploadRejectedException(RejectCodes.EmptyFile, "The file is empty.");
        if (content.Length > maxBytes)
            throw new UploadRejectedException(RejectCodes.FileTooLarge, "The file is larger than allowed.",
                new Dictionary<string, string> { ["maxMb"] = (maxBytes / (1024 * 1024)).ToString(System.Globalization.CultureInfo.InvariantCulture) });

        var span = content.AsSpan();
        if (span.StartsWith(Ole))
        {
            // Office keeps a password-protected .xlsx in an OLE container; a real .xls is one too.
            if (kind == Xlsx) throw new UploadRejectedException(RejectCodes.PasswordProtected, "This workbook is password-protected. Remove the password in Excel (File → Info → Protect Workbook) and upload it again.");
            throw new UploadRejectedException(RejectCodes.TypeMismatch, "The file's content does not match its .csv name.");
        }
        if (span.Length >= 2 && span[0] == (byte)'M' && span[1] == (byte)'Z')
            throw new UploadRejectedException(RejectCodes.Executable, "This is a program, not a spreadsheet.");

        if (kind == Xlsx)
        {
            if (!span.StartsWith(Zip)) throw new UploadRejectedException(RejectCodes.TypeMismatch, "The file's content is not an Excel workbook, though its name ends in .xlsx.");
            InspectZip(content);
        }
        else
        {
            if (span.StartsWith(Zip)) throw new UploadRejectedException(RejectCodes.TypeMismatch, "The file is a workbook or archive, though its name ends in .csv.");
            if (span.IndexOf((byte)0) >= 0) throw new UploadRejectedException(RejectCodes.TypeMismatch, "The file holds binary data, not CSV text.");
        }
        return kind;
    }

    private static void InspectZip(byte[] content)
    {
        ZipArchive zip;
        try { zip = new ZipArchive(new MemoryStream(content, writable: false), ZipArchiveMode.Read); }
        catch (InvalidDataException) { throw new UploadRejectedException(RejectCodes.CorruptFile, "The workbook is damaged and can't be opened."); }
        using (zip)
        {
            if (zip.Entries.Count > MaxZipEntries) throw new UploadRejectedException(RejectCodes.ZipBomb, "The workbook has an unusual structure (too many parts) and was not opened.");
            long total = 0;
            bool hasTypes = false, hasWorkbook = false;
            foreach (var e in zip.Entries)
            {
                total += e.Length;
                if (total > MaxUncompressedBytes) throw new UploadRejectedException(RejectCodes.ZipBomb, "The workbook expands to far more data than its size suggests and was not opened.");
                if (e.Length > RatioCheckFromBytes && e.Length > (long)MaxCompressionRatio * Math.Max(1, e.CompressedLength))
                    throw new UploadRejectedException(RejectCodes.ZipBomb, "The workbook expands to far more data than its size suggests and was not opened.");
                var name = e.FullName.Replace('\\', '/');
                if (name.Equals("[Content_Types].xml", StringComparison.OrdinalIgnoreCase)) hasTypes = true;
                if (name.Equals("xl/workbook.xml", StringComparison.OrdinalIgnoreCase)) hasWorkbook = true;
                if (name.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase) || name.EndsWith("vbaProjectSignature.bin", StringComparison.OrdinalIgnoreCase))
                    throw new UploadRejectedException(RejectCodes.MacroEnabled, "This workbook contains macros, which are not accepted. Save it as .xlsx (Excel Workbook) without macros and upload that.");
            }
            if (!hasTypes || !hasWorkbook) throw new UploadRejectedException(RejectCodes.TypeMismatch, "The file is a zip archive but not an Excel workbook.");

            foreach (var e in zip.Entries)
            {
                var name = e.FullName;
                if (!(name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))) continue;
                CheckProlog(e);
                if (name.Equals("[Content_Types].xml", StringComparison.OrdinalIgnoreCase)) CheckContentTypes(e);
            }
        }
    }

    /// <summary>Reads an XML part up to its root element with DTDs prohibited: any DOCTYPE (entity tricks) is refused.</summary>
    private static void CheckProlog(ZipArchiveEntry e)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersFromEntities = 0, CloseInput = true };
        try
        {
            using var r = XmlReader.Create(e.Open(), settings);
            while (r.Read())
                if (r.NodeType == XmlNodeType.Element) return;
        }
        catch (XmlException ex) when (ex.Message.Contains("DTD", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("DOCTYPE", StringComparison.OrdinalIgnoreCase))
        {
            throw new UploadRejectedException(RejectCodes.XmlEntities, "The workbook contains XML declarations that are not allowed (possible attack) and was not opened.");
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or IOException)
        {
            throw new UploadRejectedException(RejectCodes.CorruptFile, "The workbook is damaged and can't be opened.");
        }
    }

    private static void CheckContentTypes(ZipArchiveEntry e)
    {
        using var s = e.Open();
        using var r = new StreamReader(s, Encoding.UTF8);
        var buf = new char[256 * 1024];
        var n = r.ReadBlock(buf, 0, buf.Length);
        var text = new string(buf, 0, n);
        if (text.Contains("macroEnabled", StringComparison.OrdinalIgnoreCase) || text.Contains("vbaProject", StringComparison.OrdinalIgnoreCase))
            throw new UploadRejectedException(RejectCodes.MacroEnabled, "This workbook contains macros, which are not accepted. Save it as .xlsx (Excel Workbook) without macros and upload that.");
        if (!text.Contains("spreadsheetml.sheet.main+xml", StringComparison.OrdinalIgnoreCase))
            throw new UploadRejectedException(RejectCodes.TypeMismatch, "The file is an Office document but not an Excel workbook.");
    }

    /// <summary>UTF-8 text of a CSV file (BOM removed), or <see cref="RejectCodes.CsvNotUtf8"/>.</summary>
    public static string DecodeCsv(byte[] content)
    {
        if (content.Length >= 2 && ((content[0] == 0xFF && content[1] == 0xFE) || (content[0] == 0xFE && content[1] == 0xFF)))
            throw new UploadRejectedException(RejectCodes.CsvNotUtf8, "The CSV file is saved as UTF-16. In Excel choose \"CSV UTF-8 (Comma delimited)\" and save it again.");
        var start = content.Length >= 3 && content[0] == 0xEF && content[1] == 0xBB && content[2] == 0xBF ? 3 : 0;
        try { return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(content, start, content.Length - start); }
        catch (DecoderFallbackException)
        {
            throw new UploadRejectedException(RejectCodes.CsvNotUtf8, "The CSV file is not UTF-8 text, so Bangla and other letters would be lost. In Excel choose \"CSV UTF-8 (Comma delimited)\" and save it again.");
        }
    }
}
