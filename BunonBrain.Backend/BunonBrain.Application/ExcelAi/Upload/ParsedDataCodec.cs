using System.Globalization;
using System.IO.Compression;
using System.Text.Json;

namespace BunonBrain.Application.ExcelAi.Upload;

/// <summary>
/// The parsed rows of a dataset as gzip-compressed JSON, kept in the private
/// file store next to the uploaded file and deleted with it. Values keep their
/// column's type (numbers as JSON numbers, dates as yyyy-MM-dd), so a dataset
/// reads back exactly as it was profiled.
/// </summary>
public static class ParsedDataCodec
{
    public const int FormatVersion = 1;
    /// <summary>Decompressed size limit when reading back (protects against a damaged or replaced object).</summary>
    public const long MaxDecodedBytes = 1L * 1024 * 1024 * 1024;

    public static byte[] Encode(IReadOnlyList<ParsedSheet> sheets)
    {
        using var buffer = new MemoryStream();
        using (var gz = new GZipStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
        using (var w = new Utf8JsonWriter(gz))
        {
            w.WriteStartObject();
            w.WriteNumber("v", FormatVersion);
            w.WriteStartArray("sheets");
            foreach (var s in sheets)
            {
                w.WriteStartObject();
                w.WriteString("name", s.Name);
                w.WriteStartArray("columns");
                foreach (var c in s.Columns)
                {
                    w.WriteStartObject();
                    w.WriteString("name", c.Name);
                    w.WriteString("type", c.Type);
                    if (c.Unit is null) w.WriteNull("unit"); else w.WriteString("unit", c.Unit);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteStartArray("sourceRows");
                foreach (var r in s.SourceRows) w.WriteNumberValue(r);
                w.WriteEndArray();
                w.WriteStartArray("rows");
                foreach (var row in s.Rows)
                {
                    w.WriteStartArray();
                    foreach (var v in row)
                    {
                        switch (v)
                        {
                            case null: w.WriteNullValue(); break;
                            case decimal d: w.WriteNumberValue(d); break;
                            case DateOnly d: w.WriteStringValue(d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)); break;
                            case bool b: w.WriteBooleanValue(b); break;
                            default: w.WriteStringValue(Convert.ToString(v, CultureInfo.InvariantCulture)); break;
                        }
                    }
                    w.WriteEndArray();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return buffer.ToArray();
    }

    public static IReadOnlyList<ParsedSheet> Decode(byte[] data)
    {
        using var gz = new GZipStream(new MemoryStream(data, writable: false), CompressionMode.Decompress);
        using var plain = new MemoryStream();
        var buf = new byte[81920];
        int n;
        while ((n = gz.Read(buf, 0, buf.Length)) > 0)
        {
            if (plain.Length + n > MaxDecodedBytes) throw new InvalidDataException("Parsed data is larger than allowed.");
            plain.Write(buf, 0, n);
        }
        using var doc = JsonDocument.Parse(plain.ToArray());
        var root = doc.RootElement;
        if (root.GetProperty("v").GetInt32() != FormatVersion) throw new InvalidDataException("Unknown parsed data version.");
        var sheets = new List<ParsedSheet>();
        foreach (var s in root.GetProperty("sheets").EnumerateArray())
        {
            var columns = s.GetProperty("columns").EnumerateArray()
                .Select(c => new ParsedColumn(c.GetProperty("name").GetString()!, c.GetProperty("type").GetString()!,
                    c.GetProperty("unit").ValueKind == JsonValueKind.Null ? null : c.GetProperty("unit").GetString())).ToList();
            var sourceRows = s.GetProperty("sourceRows").EnumerateArray().Select(x => x.GetInt32()).ToList();
            var rows = new List<object?[]>();
            foreach (var r in s.GetProperty("rows").EnumerateArray())
            {
                var row = new object?[columns.Count];
                var i = 0;
                foreach (var v in r.EnumerateArray())
                {
                    if (i >= columns.Count) throw new InvalidDataException("Row wider than its columns.");
                    row[i] = v.ValueKind == JsonValueKind.Null ? null : columns[i].Type switch
                    {
                        DatasetTypes.Number => v.GetDecimal(),
                        DatasetTypes.Date => DateOnly.ParseExact(v.GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                        DatasetTypes.Boolean => v.GetBoolean(),
                        _ => v.GetString(),
                    };
                    i++;
                }
                rows.Add(row);
            }
            sheets.Add(new ParsedSheet(s.GetProperty("name").GetString()!, columns, sourceRows, rows));
        }
        return sheets;
    }
}
