using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using BunonBrain.Application.ExcelAi.Upload;

namespace BunonBrain.Application.ExcelAi.Runtime;

/// <summary>A number as written in the model's text: <see cref="Mantissa"/> × <see cref="Scale"/> (k, lakh, crore, million), shown to <see cref="Decimals"/> places.</summary>
public sealed record TextNumber(string Raw, decimal Mantissa, int Decimals, decimal Scale)
{
    public decimal Value => Mantissa * Scale;
}

/// <summary>
/// The provenance check of XL-02: every number in the assistant's words must be one the run
/// actually has, from a tool result, the person's own messages, or the dates in the context.
/// A written number matches a known value when the value, rounded the way it is shown
/// (same decimals, same unit word), equals it. Signs are ignored ("short by 500" ↔ −500).
/// </summary>
public sealed partial class NumberLedger
{
    private readonly HashSet<decimal> _exact = new();
    private readonly List<decimal> _all = new();

    /// <summary>Numbers that need no source: zero and one ("one line", "no orders").</summary>
    private static readonly decimal[] Trivial = { 0m, 1m };

    public int Count => _all.Count;

    public void Add(decimal v)
    {
        v = Math.Abs(v);
        if (_exact.Add(v)) _all.Add(v);
    }

    public void AddDate(DateOnly d)
    {
        Add(d.Day); Add(d.Month); Add(d.Year); Add(d.Year % 100);
    }

    /// <summary>Every number written in a text (identifiers like "L2" or "PO4501" excepted).</summary>
    public void AddText(string? s)
    {
        foreach (var n in Extract(s)) { Add(n.Value); Add(n.Mantissa); }
    }

    /// <summary>A cell, total or any JSON value: numbers, dates (day, month, year) and numbers inside text.</summary>
    public void AddValue(object? value)
    {
        switch (value)
        {
            case null: return;
            case decimal m: Add(m); return;
            case int i: Add(i); return;
            case long l: Add(l); return;
            case double d when double.IsFinite(d): Add((decimal)d); return;
            case float f when float.IsFinite(f): Add((decimal)f); return;
            case DateOnly date: AddDate(date); return;
            case DateTime dt: AddDate(DateOnly.FromDateTime(dt)); return;
            case DateTimeOffset dto: AddDate(DateOnly.FromDateTime(dto.UtcDateTime)); return;
            case string s: AddText(s); return;
            case JsonElement e: AddJson(e); return;
            case bool: return;
            default: AddText(Convert.ToString(value, CultureInfo.InvariantCulture)); return;
        }
    }

    public void AddJson(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Number: if (e.TryGetDecimal(out var d)) Add(d); break;
            case JsonValueKind.String: AddText(e.GetString()); break;
            case JsonValueKind.Array: foreach (var x in e.EnumerateArray()) AddJson(x); break;
            case JsonValueKind.Object: foreach (var p in e.EnumerateObject()) AddJson(p.Value); break;
        }
    }

    public bool Covers(TextNumber n)
    {
        var value = Math.Abs(n.Value);
        if (Trivial.Contains(value) || _exact.Contains(value)) return true;
        var shown = Math.Abs(n.Mantissa);
        foreach (var r in _all)
        {
            var scaled = r / n.Scale;
            if (Math.Round(scaled, n.Decimals, MidpointRounding.AwayFromZero) == shown) return true;
            if (Math.Round(scaled, n.Decimals, MidpointRounding.ToEven) == shown) return true;
        }
        return false;
    }

    /// <summary>The numbers in <paramref name="text"/> that the run can't account for.</summary>
    public IReadOnlyList<string> Unverified(string? text) =>
        Extract(text).Where(n => !Covers(n)).Select(n => n.Raw).Distinct(StringComparer.Ordinal).ToList();

    // Digits (Latin, after Bangla digits are converted), Western or lakh grouping, decimals.
    [GeneratedRegex(@"(?<![A-Za-z\d.,])(\d{1,3}(?:,\d{2,3})+|\d+)(?:\.(\d+))?", RegexOptions.CultureInvariant)]
    private static partial Regex NumberCore();

    [GeneratedRegex(@"^\s?(k|lakhs?|lacs?|crores?|cr|mn|million)(?![\p{L}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Suffix();

    [GeneratedRegex(@"^(st|nd|rd|th)(?![\p{L}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Ordinal();

    public static IReadOnlyList<TextNumber> Extract(string? text)
    {
        var list = new List<TextNumber>();
        if (string.IsNullOrEmpty(text)) return list;
        var s = ValueNormalizer.AsciiDigits(text);
        foreach (Match m in NumberCore().Matches(s))
        {
            var rest = s[(m.Index + m.Length)..];
            if (Ordinal().IsMatch(rest)) continue;
            var intPart = m.Groups[1].Value.Replace(",", "", StringComparison.Ordinal);
            var frac = m.Groups[2].Success ? m.Groups[2].Value : "";
            if (!decimal.TryParse(frac.Length > 0 ? $"{intPart}.{frac}" : intPart, NumberStyles.Number, CultureInfo.InvariantCulture, out var mantissa)) continue;
            var scale = 1m;
            var raw = m.Value;
            var sfx = Suffix().Match(rest);
            if (sfx.Success)
            {
                scale = sfx.Groups[1].Value.ToLowerInvariant() switch
                {
                    "k" => 1_000m,
                    "lakh" or "lakhs" or "lac" or "lacs" => 100_000m,
                    "crore" or "crores" or "cr" => 10_000_000m,
                    _ => 1_000_000m,
                };
                raw += sfx.Value;
            }
            list.Add(new TextNumber(raw.Trim(), mantissa, frac.Length, scale));
        }
        return list;
    }
}
