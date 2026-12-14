using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BunonBrain.Application.ExcelAi.Upload;

/// <summary>Day/month order of numeric text dates such as 03/04/2026.</summary>
public enum DateOrder { Dmy, Mdy }

/// <summary>
/// Turns cell text into numbers and dates the way people in Bangladeshi
/// factories write them: Bangla digits (০–৯), thousands separators (1,234,567
/// and lakh style 12,34,567), percent, Taka and other currency marks, "/-"
/// after amounts, accounting negatives "(1,200)", and dates in day/month/year
/// order. Identifiers keep their text: a leading zero ("007") or more than 15
/// digits never becomes a number. Pure.
/// </summary>
public static class ValueNormalizer
{
    private const RegexOptions Opt = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Compiled;

    private static readonly Regex NumberRx = new(
        @"^(?<n1>[-+])?\s*(?<c1>৳|tk\.?|bdt|us\$|\$|usd|€|eur|£|gbp)?\s*(?<n2>[-+])?(?<num>\d{1,3}(?:,\d{2,3})*,\d{3}(?:\.\d+)?|\d+(?:\.\d+)?|\.\d+)\s*(?<pct>%)?\s*(?<c2>৳|tk\.?|taka|bdt|usd|eur|gbp|/-)?$", Opt);

    private static readonly Regex IsoDateRx = new(@"^(?<y>\d{4})[-/.](?<m>\d{1,2})[-/.](?<d>\d{1,2})(?:[T ](?<h>\d{1,2}):(?<mi>\d{2})(?::(?<s>\d{2})(?:\.\d+)?)?(?:Z|[+-]\d{2}:?\d{2})?)?$", Opt);
    private static readonly Regex NumericDateRx = new(@"^(?<a>\d{1,2})[-/.](?<b>\d{1,2})[-/.](?<y>\d{4}|\d{2})(?:\s+(?<h>\d{1,2}):(?<mi>\d{2})(?::(?<s>\d{2}))?\s*(?<ap>am|pm)?)?$", Opt);
    private static readonly Regex DayMonthNameRx = new(@"^(?<d>\d{1,2})(?:st|nd|rd|th)?[\s\-/.,]*(?<mon>[a-z]{3,9})\.?[\s\-/.,]*(?<y>\d{4}|\d{2})$", Opt);
    private static readonly Regex MonthNameDayRx = new(@"^(?<mon>[a-z]{3,9})\.?\s+(?<d>\d{1,2})(?:st|nd|rd|th)?,?\s+(?<y>\d{4})$", Opt);

    private static readonly string[] Months = { "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec" };

    /// <summary>Bangla digits ০–৯ as ASCII 0–9; other characters unchanged.</summary>
    public static string AsciiDigits(string s)
    {
        if (s.All(c => c < '০' || c > '৯')) return s;
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) sb.Append(c is >= '০' and <= '৯' ? (char)('0' + (c - '০')) : c);
        return sb.ToString();
    }

    /// <summary>
    /// A number written as text. <paramref name="unit"/> is <c>%</c> (the value is as written: "85%" → 85)
    /// or a currency code (<c>BDT</c>, <c>USD</c>, <c>EUR</c>, <c>GBP</c>), else null.
    /// </summary>
    public static bool TryNumber(string? raw, out decimal value, out string? unit)
    {
        value = 0; unit = null;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var s = AsciiDigits(raw.Trim());
        var negative = false;
        if (s.Length > 2 && s[0] == '(' && s[^1] == ')') { negative = true; s = s[1..^1].Trim(); }
        if (s.Length > 40) return false;
        var m = NumberRx.Match(s);
        if (!m.Success) return false;
        var num = m.Groups["num"].Value;
        var plain = num.Replace(",", "");
        // Identifiers: "007", "0123", and long digit strings (bar codes, phone numbers) stay text.
        if (!num.Contains('.') && !num.Contains(',') && plain.Length > 1 && plain[0] == '0') return false;
        if (plain.Replace(".", "").Length > 15) return false;
        if (!decimal.TryParse(plain, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value)) return false;
        var minus = (m.Groups["n1"].Value + m.Groups["n2"].Value).Count(c => c == '-') + (negative ? 1 : 0);
        if (minus > 1) return false;
        if (minus == 1) value = -value;
        var cur = (m.Groups["c1"].Success && m.Groups["c1"].Length > 0 ? m.Groups["c1"].Value : m.Groups["c2"].Value).ToLowerInvariant();
        if (m.Groups["pct"].Success && m.Groups["pct"].Length > 0)
        {
            if (cur.Length > 0) return false;
            unit = "%";
        }
        else unit = Currency(cur);
        return true;
    }

    /// <summary>Currency code for a symbol or word as written in a cell or number format; null when none.</summary>
    public static string? Currency(string token) => token.Trim().ToLowerInvariant() switch
    {
        "" => null,
        "৳" or "tk" or "tk." or "taka" or "bdt" or "/-" => "BDT",
        "$" or "us$" or "usd" => "USD",
        "€" or "eur" => "EUR",
        "£" or "gbp" => "GBP",
        _ => null,
    };

    /// <summary>The two leading parts of a numeric text date ("03/04/2026" → 3, 4), to work out a column's day/month order.</summary>
    public static bool NumericDateParts(string? raw, out int first, out int second)
    {
        first = second = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var m = NumericDateRx.Match(AsciiDigits(raw.Trim()));
        if (!m.Success) return false;
        first = int.Parse(m.Groups["a"].Value, CultureInfo.InvariantCulture);
        second = int.Parse(m.Groups["b"].Value, CultureInfo.InvariantCulture);
        return true;
    }

    /// <summary>A date (and maybe time) written as text. Two-digit years are 20yy.</summary>
    public static bool TryDate(string? raw, DateOrder order, out DateTime value, out bool hasTime)
    {
        value = default; hasTime = false;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var s = AsciiDigits(raw.Trim());
        if (s.Length > 40) return false;

        var m = IsoDateRx.Match(s);
        if (m.Success) return Make(I(m, "y"), I(m, "m"), I(m, "d"), m, null, out value, out hasTime);

        m = NumericDateRx.Match(s);
        if (m.Success)
        {
            var (a, b) = (I(m, "a"), I(m, "b"));
            var (d, mo) = order == DateOrder.Dmy ? (a, b) : (b, a);
            return Make(Year(m.Groups["y"].Value), mo, d, m, m.Groups["ap"].Success ? m.Groups["ap"].Value : null, out value, out hasTime);
        }

        m = DayMonthNameRx.Match(s);
        if (!m.Success) m = MonthNameDayRx.Match(s);
        if (m.Success)
        {
            var mon = MonthIndex(m.Groups["mon"].Value);
            if (mon == 0) return false;
            return Make(Year(m.Groups["y"].Value), mon, I(m, "d"), null, null, out value, out hasTime);
        }
        return false;
    }

    /// <summary>Bool written as text: TRUE/FALSE only (yes/no columns stay text).</summary>
    public static bool TryBool(string? raw, out bool value)
    {
        value = false;
        var s = raw?.Trim();
        if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) { value = true; return true; }
        return string.Equals(s, "false", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// An Excel date serial as a date and time. 1900 system: serial 1 is 1900-01-01 and Excel's
    /// phantom 29 Feb 1900 (serial 60) is skipped; 1904 system: serial 0 is 1904-01-01.
    /// False for serials outside 1 … 2,958,465 (31 Dec 9999).
    /// </summary>
    public static bool TryFromSerial(double serial, bool date1904, out DateTime value)
    {
        value = default;
        if (double.IsNaN(serial) || serial < (date1904 ? 0 : 1) || serial > 2_958_465) return false;
        var days = Math.Floor(serial);
        var ticks = (long)Math.Round((serial - days) * TimeSpan.TicksPerDay / TimeSpan.TicksPerSecond) * TimeSpan.TicksPerSecond;
        DateTime day;
        if (date1904) day = new DateTime(1904, 1, 1).AddDays(days);
        else if (days < 60) day = new DateTime(1899, 12, 31).AddDays(days);
        else if (days == 60) day = new DateTime(1900, 2, 28);
        else day = new DateTime(1899, 12, 30).AddDays(days);
        value = day.AddTicks(ticks);
        return true;
    }

    private static int I(Match m, string g) => int.Parse(m.Groups[g].Value, CultureInfo.InvariantCulture);
    private static int Year(string y) => y.Length == 2 ? 2000 + int.Parse(y, CultureInfo.InvariantCulture) : int.Parse(y, CultureInfo.InvariantCulture);

    private static int MonthIndex(string name)
    {
        var n = name.ToLowerInvariant();
        if (n == "sept") n = "sep";
        for (var i = 0; i < Months.Length; i++)
            if (n == Months[i] || n.Equals(CultureInfo.InvariantCulture.DateTimeFormat.MonthNames[i], StringComparison.OrdinalIgnoreCase))
                return i + 1;
        return 0;
    }

    private static bool Make(int y, int mo, int d, Match? time, string? ampm, out DateTime value, out bool hasTime)
    {
        value = default; hasTime = false;
        if (y < 1900 || y > 2200 || mo < 1 || mo > 12 || d < 1 || d > DateTime.DaysInMonth(y, mo)) return false;
        int h = 0, mi = 0, s = 0;
        if (time is not null && time.Groups["h"].Success)
        {
            h = I(time, "h"); mi = I(time, "mi"); s = time.Groups["s"].Success ? I(time, "s") : 0;
            if (ampm is not null)
            {
                if (h < 1 || h > 12) return false;
                if (ampm.Equals("pm", StringComparison.OrdinalIgnoreCase) && h < 12) h += 12;
                if (ampm.Equals("am", StringComparison.OrdinalIgnoreCase) && h == 12) h = 0;
            }
            if (h > 23 || mi > 59 || s > 59) return false;
            hasTime = h != 0 || mi != 0 || s != 0;
        }
        value = new DateTime(y, mo, d, h, mi, s, DateTimeKind.Unspecified);
        return true;
    }
}
