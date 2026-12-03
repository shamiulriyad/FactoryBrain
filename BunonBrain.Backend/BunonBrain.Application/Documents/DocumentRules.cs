using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BunonBrain.Application.Documents;

/// <summary>One finding of the checks: a missing value, an error (blocks submission) or a warning.</summary>
public sealed record DocumentIssue(string Field, string Code, string Message);

/// <summary>The result of checking a document's content.</summary>
public sealed class DocumentChecks
{
    public List<DocumentIssue> Missing { get; } = new();
    public List<DocumentIssue> Errors { get; } = new();
    public List<DocumentIssue> Warnings { get; } = new();

    public bool CanSubmit => Missing.Count == 0 && Errors.Count == 0;

    public void Miss(string field, string label, string? why = null) => Missing.Add(new DocumentIssue(field, "missing", why ?? $"{label} is required."));
    public void Error(string field, string code, string message) => Errors.Add(new DocumentIssue(field, code, message));
    public void Warn(string field, string code, string message) => Warnings.Add(new DocumentIssue(field, code, message));

    public string ToJson() => JsonSerializer.Serialize(new { missing = Missing, errors = Errors, warnings = Warnings }, DocJson.Options);

    public static DocumentChecks FromJson(string? json)
    {
        var c = new DocumentChecks();
        if (string.IsNullOrWhiteSpace(json)) return c;
        try
        {
            var node = JsonNode.Parse(json) as JsonObject;
            void Load(string key, List<DocumentIssue> into)
            {
                if (node?[key] is not JsonArray arr) return;
                foreach (var i in arr.OfType<JsonObject>())
                    into.Add(new DocumentIssue(i["field"]?.GetValue<string>() ?? "", i["code"]?.GetValue<string>() ?? "", i["message"]?.GetValue<string>() ?? ""));
            }
            Load("missing", c.Missing); Load("errors", c.Errors); Load("warnings", c.Warnings);
        }
        catch (JsonException) { }
        return c;
    }
}

public static class DocJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static JsonObject Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new JsonObject();
        try { return JsonNode.Parse(json) as JsonObject ?? new JsonObject(); }
        catch (JsonException) { return new JsonObject(); }
    }

    public static string? Str(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        switch (v.GetValueKind())
        {
            case JsonValueKind.String:
                var s = v.GetValue<string>();
                return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
            case JsonValueKind.True: return "true";
            case JsonValueKind.False: return "false";
            case JsonValueKind.Number: return v.ToJsonString();
            default: return null;
        }
    }

    /// <summary>A number from a JSON number of any CLR type, or from a numeric string ("1,200.50").</summary>
    public static decimal? Dec(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        var kind = v.GetValueKind();
        var raw = kind switch
        {
            JsonValueKind.Number => v.ToJsonString(),
            JsonValueKind.String => v.GetValue<string>().Replace(",", "").Trim(),
            _ => null,
        };
        return raw is not null && decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    public static DateOnly? Date(JsonNode? n)
    {
        var s = Str(n);
        return s is not null && DateOnly.TryParseExact(s.Length >= 10 ? s[..10] : s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    }

    public static bool Empty(JsonNode? n) => n switch
    {
        null => true,
        JsonArray a => a.Count == 0,
        JsonValue => Str(n) is null,
        _ => false,
    };

    public static JsonArray Rows(JsonObject data, string key) => data[key] as JsonArray ?? new JsonArray();

    public static JsonValue Num(decimal value, int decimals = 3) => JsonValue.Create(Math.Round(value, decimals, MidpointRounding.AwayFromZero));
}

/// <summary>An ISO 2859-1 single sampling plan (normal inspection).</summary>
public sealed record AqlPlan(char CodeLetter, int SampleSize, int Accept, int Reject);

/// <summary>
/// ISO 2859-1 single sampling, normal inspection, general inspection levels
/// I–III and AQL 1.0–6.5 (the values garment buyers use). Arrows in the
/// standard's table are resolved to the first plan below (↓) or above (↑),
/// which can change the sample size for that AQL.
/// </summary>
public static class AqlCalculator
{
    public static readonly string[] Aqls = { "1.0", "1.5", "2.5", "4.0", "6.5" };
    private const int Down = -1, Up = -2;

    private static readonly (int MaxLot, char I, char II, char III)[] Letters =
    {
        (8, 'A', 'A', 'B'), (15, 'A', 'B', 'C'), (25, 'B', 'C', 'D'), (50, 'C', 'D', 'E'), (90, 'C', 'E', 'F'), (150, 'D', 'F', 'G'),
        (280, 'E', 'G', 'H'), (500, 'F', 'H', 'J'), (1200, 'G', 'J', 'K'), (3200, 'H', 'K', 'L'), (10000, 'J', 'L', 'M'), (35000, 'K', 'M', 'N'),
        (150000, 'L', 'N', 'P'), (500000, 'M', 'P', 'Q'), (int.MaxValue, 'N', 'Q', 'R'),
    };

    private static readonly (char Letter, int Sample, int[] Ac)[] Table =
    {
        ('A', 2,    new[] { Down, Down, Down, Down, 0 }),
        ('B', 3,    new[] { Down, Down, Down, 0, Up }),
        ('C', 5,    new[] { Down, Down, 0, Up, Down }),
        ('D', 8,    new[] { Down, 0, Up, Down, 1 }),
        ('E', 13,   new[] { 0, Up, Down, 1, 2 }),
        ('F', 20,   new[] { Up, Down, 1, 2, 3 }),
        ('G', 32,   new[] { Down, 1, 2, 3, 5 }),
        ('H', 50,   new[] { 1, 2, 3, 5, 7 }),
        ('J', 80,   new[] { 2, 3, 5, 7, 10 }),
        ('K', 125,  new[] { 3, 5, 7, 10, 14 }),
        ('L', 200,  new[] { 5, 7, 10, 14, 21 }),
        ('M', 315,  new[] { 7, 10, 14, 21, Up }),
        ('N', 500,  new[] { 10, 14, 21, Up, Up }),
        ('P', 800,  new[] { 14, 21, Up, Up, Up }),
        ('Q', 1250, new[] { 21, Up, Up, Up, Up }),
        ('R', 2000, new[] { Up, Up, Up, Up, Up }),
    };

    public static char? CodeLetter(int lotSize, string level)
    {
        if (lotSize < 2) return null;
        var row = Letters.First(l => lotSize <= l.MaxLot);
        return level switch { "I" => row.I, "II" => row.II, "III" => row.III, _ => null };
    }

    public static int SampleSizeOf(char letter) => Table.First(t => t.Letter == letter).Sample;

    /// <summary>The plan for a lot, level and AQL; null when an input is outside the table.</summary>
    public static AqlPlan? Plan(int lotSize, string level, string aql)
    {
        var letter = CodeLetter(lotSize, level);
        var col = Array.IndexOf(Aqls, aql);
        if (letter is null || col < 0) return null;
        var i = Array.FindIndex(Table, t => t.Letter == letter);
        // Follow the arrows to the first row that has a plan in this column.
        for (var guard = 0; guard < Table.Length; guard++)
        {
            var ac = Table[i].Ac[col];
            if (ac >= 0)
            {
                // The sample can't be larger than the lot: inspect every piece.
                var n = Math.Min(Table[i].Sample, lotSize);
                return new AqlPlan(Table[i].Letter, n, ac, ac + 1);
            }
            i += ac == Down ? 1 : -1;
            if (i < 0 || i >= Table.Length) return null;
        }
        return null;
    }
}

/// <summary>
/// Deterministic calculations and validation of document content. Computed
/// fields are always recalculated here from the entered values (a value
/// typed or extracted into a computed field is overwritten); validation
/// reports missing required values, malformed values and business-rule
/// violations. Nothing is guessed: a total that can't be computed stays empty.
/// </summary>
public static class DocumentRules
{
    /// <summary>Recalculate the computed fields of form types in place.</summary>
    public static void Compute(DocumentTypeDef type, JsonObject d, DocumentChecks? checks = null)
    {
        decimal? D(JsonNode? n) => DocJson.Dec(n);
        void Set(JsonObject o, string k, decimal? v, int dp = 3) { if (v is { } x) o[k] = DocJson.Num(x, dp); else o.Remove(k); }

        switch (type.Code)
        {
            case "store.grn":
            {
                decimal accepted = 0, amount = 0; var anyCost = false;
                foreach (var r in DocJson.Rows(d, "items").OfType<JsonObject>())
                {
                    var acc = D(r["acceptedQty"]); var cost = D(r["unitCost"]);
                    if (acc is { } a) accepted += a;
                    var amt = acc is { } q && cost is { } c ? q * c : (decimal?)null;
                    Set(r, "amount", amt, 2);
                    if (amt is { } m) { amount += m; anyCost = true; }
                }
                Set(d, "totalAccepted", accepted);
                Set(d, "totalAmount", anyCost ? amount : null, 2);
                var rolls = DocJson.Rows(d, "rolls").Count;
                Set(d, "rollCount", rolls > 0 ? rolls : null, 0);
                break;
            }
            case "hr.leave":
            {
                var f = DocJson.Date(d["fromDate"]); var t = DocJson.Date(d["toDate"]);
                Set(d, "days", f is { } a && t is { } b && b >= a ? b.DayNumber - a.DayNumber + 1 : null, 0);
                break;
            }
            case "qc.aql":
                ComputeAql(d, checks);
                break;
            case "procurement.supplier_po":
            case "procurement.pi":
            case "accounts.supplier_bill":
            {
                // Amount = quantity × unit price per line; totals over the lines that have them.
                var table = type.Code == "procurement.supplier_po" ? "items" : "lines";
                decimal qty = 0, value = 0; var anyQty = false; var anyValue = false;
                foreach (var r in DocJson.Rows(d, table).OfType<JsonObject>())
                {
                    var q = D(r["quantity"]); var p = D(r["unitPrice"]);
                    var amt = q is { } a && p is { } b ? a * b : (decimal?)null;
                    Set(r, "amount", amt, 2);
                    if (q is { } x) { qty += x; anyQty = true; }
                    if (amt is { } m) { value += m; anyValue = true; }
                }
                Set(d, "totalQuantity", anyQty ? qty : null);
                Set(d, "totalValue", anyValue ? value : null, 2);
                break;
            }
            case "commercial.export_lc":
                Set(d, "maxValue", D(d["lcValue"]) is { } lv ? lv * (1 + (D(d["tolerancePct"]) ?? 0) / 100m) : null, 2);
                break;
            case "commercial.bank_submission":
            {
                var bill = D(d["billValue"]); var got = D(d["realizedAmount"]);
                Set(d, "shortfall", bill is { } b && got is { } g ? Math.Max(0, b - g) : null, 2);
                Set(d, "daysToRealize", DocJson.Date(d["submittedOn"]) is { } s && DocJson.Date(d["realizedOn"]) is { } r ? r.DayNumber - s.DayNumber : null, 0);
                break;
            }
            case "store.gate_pass":
            {
                decimal total = 0, outstanding = 0;
                var returnable = DocJson.Str(d["passType"]) == "RETURNABLE" && DocJson.Str(d["direction"]) == "OUT";
                foreach (var r in DocJson.Rows(d, "items").OfType<JsonObject>())
                {
                    var q = D(r["quantity"]) ?? 0;
                    total += q;
                    if (returnable) outstanding += Math.Max(0, q - (D(r["returnedQty"]) ?? 0));
                }
                Set(d, "totalQuantity", total);
                Set(d, "outstanding", returnable ? outstanding : null);
                break;
            }
            case "accounts.salary_sheet":
            {
                decimal gross = 0, net = 0; var count = 0;
                foreach (var r in DocJson.Rows(d, "rows").OfType<JsonObject>())
                {
                    count++;
                    var g = (D(r["basic"]) ?? 0) + (D(r["allowances"]) ?? 0) + (D(r["otHours"]) is { } h && D(r["otRate"]) is { } rate ? h * rate : 0);
                    var n = g - (D(r["deductions"]) ?? 0);
                    Set(r, "gross", g, 2);
                    Set(r, "net", n, 2);
                    gross += g; net += n;
                }
                Set(d, "workers", count, 0);
                Set(d, "totalGross", count > 0 ? gross : null, 2);
                Set(d, "totalNet", count > 0 ? net : null, 2);
                break;
            }
            case "procurement.booking":
            {
                decimal required = 0, booked = 0, amount = 0; var anyAmount = false;
                foreach (var r in DocJson.Rows(d, "items").OfType<JsonObject>())
                {
                    if (D(r["requiredQty"]) is { } rq) required += rq;
                    var bq = D(r["bookedQty"]);
                    if (bq is { } b) booked += b;
                    var amt = bq is { } q && D(r["unitPrice"]) is { } p ? q * p : (decimal?)null;
                    Set(r, "amount", amt, 2);
                    if (amt is { } m) { amount += m; anyAmount = true; }
                }
                Set(d, "totalRequired", required);
                Set(d, "totalBooked", booked);
                Set(d, "totalAmount", anyAmount ? amount : null, 2);
                break;
            }
            case "merch.po":
            case "merch.order_sheet":
            {
                var rows = DocJson.Rows(d, "breakdown").OfType<JsonObject>().ToList();
                Set(d, "breakdownTotal", rows.Count == 0 ? null : rows.Sum(r => D(r["quantity"]) ?? 0), 0);
                if (type.Code == "merch.po")
                    Set(d, "totalValue", D(d["quantity"]) is { } q && D(d["unitPrice"]) is { } p ? q * p : null, 2);
                break;
            }
            case "merch.bom":
            {
                var qty = D(d["orderQuantity"]); decimal total = 0; var anyCost = false;
                foreach (var r in DocJson.Rows(d, "items").OfType<JsonObject>())
                {
                    var cons = D(r["consumption"]); var w = D(r["wastagePct"]) ?? 0; var cost = D(r["unitCost"]);
                    var req = qty is { } q && cons is { } c ? q * c * (1 + w / 100m) : (decimal?)null;
                    Set(r, "requiredQty", req);
                    var line = req is { } rq && cost is { } uc ? rq * uc : (decimal?)null;
                    Set(r, "totalCost", line, 2);
                    if (line is { } l) { total += l; anyCost = true; }
                }
                Set(d, "materialCost", anyCost ? total : null, 2);
                Set(d, "costPerPiece", anyCost && qty is > 0 ? total / qty.Value : null, 4);
                break;
            }
            case "merch.costing":
            {
                var lines = DocJson.Rows(d, "lines").OfType<JsonObject>().ToList();
                decimal? total = lines.Count == 0 ? null : lines.Sum(r => D(r["amount"]) ?? 0);
                var commercial = total is { } t ? t * (D(d["commercialPct"]) ?? 0) / 100m : (decimal?)null;
                var fob = total is { } t2 ? (t2 + (commercial ?? 0)) * (1 + (D(d["marginPct"]) ?? 0) / 100m) : (decimal?)null;
                Set(d, "totalCost", total, 4);
                Set(d, "commercialCost", commercial, 4);
                Set(d, "fobPrice", fob, 4);
                Set(d, "fobPerPiece", fob is { } f ? (DocJson.Str(d["basis"]) == "PER_DOZEN" ? f / 12m : f) : null, 4);
                break;
            }
            case "compliance.audit":
            {
                var rows = DocJson.Rows(d, "findings").OfType<JsonObject>().ToList();
                Set(d, "critical", rows.Count(r => DocJson.Str(r["severity"]) == "CRITICAL"), 0);
                Set(d, "major", rows.Count(r => DocJson.Str(r["severity"]) == "MAJOR"), 0);
                Set(d, "minor", rows.Count(r => DocJson.Str(r["severity"]) == "MINOR"), 0);
                Set(d, "open", rows.Count(r => DocJson.Str(r["status"]) != "CLOSED"), 0);
                break;
            }
            case "compliance.safety":
                Set(d, "notOk", DocJson.Rows(d, "checklist").OfType<JsonObject>().Count(r => DocJson.Str(r["result"]) == "NOT_OK"), 0);
                break;
            case "compliance.training":
                Set(d, "attendeeCount", DocJson.Rows(d, "attendees").Count, 0);
                break;
            case "commercial.invoice":
            {
                decimal qty = 0, amount = 0;
                foreach (var r in DocJson.Rows(d, "lines").OfType<JsonObject>())
                {
                    var q = D(r["quantity"]); var p = D(r["unitPrice"]);
                    var amt = q is { } a && p is { } b ? a * b : (decimal?)null;
                    Set(r, "amount", amt, 2);
                    qty += q ?? 0; amount += amt ?? 0;
                }
                Set(d, "totalQuantity", qty, 0);
                Set(d, "totalAmount", amount, 2);
                break;
            }
            case "commercial.packing_list":
            {
                decimal cartons = 0, pieces = 0, net = 0, gross = 0;
                foreach (var r in DocJson.Rows(d, "cartons").OfType<JsonObject>())
                {
                    var from = D(r["cartonFrom"]); var to = D(r["cartonTo"]); var ppc = D(r["piecesPerCarton"]);
                    var c = from is { } f && to is { } t && t >= f ? t - f + 1 : (decimal?)null;
                    Set(r, "cartons", c, 0);
                    Set(r, "pieces", c is { } cc && ppc is { } p ? cc * p : null, 0);
                    cartons += c ?? 0; pieces += (c ?? 0) * (ppc ?? 0);
                    net += (c ?? 0) * (D(r["netKg"]) ?? 0); gross += (c ?? 0) * (D(r["grossKg"]) ?? 0);
                }
                Set(d, "totalCartons", cartons, 0); Set(d, "totalPieces", pieces, 0);
                Set(d, "totalNetKg", net, 2); Set(d, "totalGrossKg", gross, 2);
                break;
            }
            case "maintenance.record":
            {
                var rows = DocJson.Rows(d, "parts").OfType<JsonObject>().ToList();
                Set(d, "partsCost", rows.Count == 0 ? null : rows.Sum(r => D(r["cost"]) ?? 0), 2);
                break;
            }
            case "maintenance.pm_plan":
            {
                var rows = DocJson.Rows(d, "tasks").OfType<JsonObject>().ToList();
                var from = DocJson.Date(d["effectiveFrom"]);
                foreach (var r in rows)
                {
                    // Never done: due from the day the plan starts.
                    var due = DocJson.Date(r["lastDoneOn"]) is { } done ? MaintenancePlan.NextDue(done, DocJson.Str(r["frequency"])) : from;
                    if (due is { } x) r["nextDueOn"] = x.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); else r.Remove("nextDueOn");
                }
                Set(d, "taskCount", rows.Count, 0);
                var machines = rows.Select(r => DocJson.Str(r["machineCode"])?.ToUpperInvariant()).Where(x => x is not null).Distinct().Count();
                Set(d, "machineCount", machines, 0);
                break;
            }
            case "qc.fabric_inspection":
            {
                var limit = FabricInspection.Limit(D(d["acceptLimit"]));
                int count = 0, failed = 0, points = 0, scoredPoints = 0; decimal yards = 0, area = 0;
                foreach (var r in DocJson.Rows(d, "rolls").OfType<JsonObject>())
                {
                    count++;
                    var p = (int)((D(r["points1"]) ?? 0) + 2 * (D(r["points2"]) ?? 0) + 3 * (D(r["points3"]) ?? 0) + 4 * (D(r["points4"]) ?? 0));
                    Set(r, "points", p, 0);
                    points += p;
                    var per = FabricInspection.Per100(p, D(r["actualLengthYd"]), D(r["cuttableWidthIn"]));
                    Set(r, "pointsPer100", per, 1);
                    if (per is { } x) { r["result"] = x > limit ? "FAIL" : "PASS"; if (x > limit) failed++; } else r.Remove("result");
                    if (D(r["actualLengthYd"]) is > 0 and { } len && D(r["cuttableWidthIn"]) is > 0 and { } w) { yards += len; area += len * w; scoredPoints += p; }
                }
                Set(d, "rollsInspected", count, 0);
                Set(d, "rollsFailed", count > 0 ? failed : null, 0);
                Set(d, "inspectedYards", count > 0 ? yards : null, 2);
                Set(d, "totalPoints", count > 0 ? points : null, 0);
                // Lot average weighted by area: the points of the measured rolls over their inspected square yards
                // (a roll without length or width can't be scored and doesn't count).
                decimal? avg = area > 0 ? scoredPoints * 3600m / area : null;
                Set(d, "averagePer100", avg, 1);
                Set(d, "inspectedPct", D(d["rollsReceived"]) is > 0 and { } rec ? count * 100m / rec : null, 1);
                if (avg is { } a) d["lotResult"] = a > limit ? "FAIL" : failed > 0 ? "PASS (rolls failed)" : "PASS"; else d.Remove("lotResult");
                break;
            }
            case "hr.appointment_letter":
            {
                var parts = new[] { "basic", "houseRent", "medical", "conveyance", "food" }.Select(k => D(d[k])).ToList();
                Set(d, "gross", parts.Any(p => p is not null) ? parts.Sum(p => p ?? 0) : null, 2);
                break;
            }
            case "compliance.fire_drill":
            {
                var alarm = ParseTime(DocJson.Str(d["alarmTime"])); var clear = ParseTime(DocJson.Str(d["allClearTime"]));
                Set(d, "evacuationMinutes", alarm is { } a && clear is { } b && b >= a ? (decimal)(b - a).TotalMinutes : null, 1);
                Set(d, "accountedPct", D(d["peopleInside"]) is > 0 and { } inside && D(d["peopleCounted"]) is { } counted ? counted * 100m / inside : null, 1);
                break;
            }
            case "security.gate_log":
                Set(d, "movementCount", DocJson.Rows(d, "movements").Count, 0);
                break;
            case "security.visitor_log":
            {
                var rows = DocJson.Rows(d, "visitors").OfType<JsonObject>().ToList();
                Set(d, "visitorCount", rows.Count, 0);
                Set(d, "stillInside", rows.Count(r => DocJson.Str(r["timeOut"]) is null), 0);
                break;
            }
            case "maintenance.spare_requisition":
            {
                decimal total = 0; var any = false;
                foreach (var r in DocJson.Rows(d, "items").OfType<JsonObject>())
                {
                    var amt = D(r["quantity"]) is { } q && D(r["unitCost"]) is { } u ? q * u : (decimal?)null;
                    Set(r, "amount", amt, 2);
                    if (amt is { } a) { total += a; any = true; }
                }
                Set(d, "totalAmount", any ? total : null, 2);
                break;
            }
        }
    }

    private static void ComputeAql(JsonObject d, DocumentChecks? checks)
    {
        foreach (var k in new[] { "codeLetter", "sampleSize", "majorAccept", "majorReject", "minorAccept", "minorReject", "result" }) d.Remove(k);
        var lot = DocJson.Dec(d["lotSize"]); var level = DocJson.Str(d["inspectionLevel"]);
        if (lot is not { } l || l < 2 || level is null) return;
        var lotSize = (int)Math.Min(l, int.MaxValue);
        if (AqlCalculator.CodeLetter(lotSize, level) is not { } letter) return;
        d["codeLetter"] = letter.ToString();
        d["sampleSize"] = Math.Min(AqlCalculator.SampleSizeOf(letter), lotSize);
        AqlPlan? Apply(string aqlKey, string prefix)
        {
            var aql = DocJson.Str(d[aqlKey]);
            if (aql is null || AqlCalculator.Plan(lotSize, level, aql) is not { } plan) return null;
            d[prefix + "Accept"] = plan.Accept;
            d[prefix + "Reject"] = plan.Reject;
            if (plan.CodeLetter != letter)
                checks?.Warn(aqlKey, "aql_arrow", $"For AQL {aql} the standard's arrow moves to code letter {plan.CodeLetter}: inspect {plan.SampleSize} pieces for {prefix} defects.");
            return plan;
        }
        var major = Apply("aqlMajor", "major");
        var minor = Apply("aqlMinor", "minor");
        var critical = DocJson.Dec(d["criticalFound"]); var mj = DocJson.Dec(d["majorFound"]); var mn = DocJson.Dec(d["minorFound"]);
        if (major is null || minor is null || critical is null || mj is null || mn is null) return;
        var fail = critical > 0 || mj >= major.Reject || mn >= minor.Reject;
        d["result"] = fail ? "FAIL" : "PASS";
    }

    /// <summary>Required values, value formats and the business rules of each type.</summary>
    public static DocumentChecks Validate(DocumentTypeDef type, JsonObject d, DateOnly today)
    {
        var c = new DocumentChecks();
        Compute(type, d, c);
        foreach (var f in type.Fields) CheckField(f, d[f.Key], f.Key, c);
        Rules(type, d, today, c);
        return c;
    }

    private static void CheckField(FieldDef f, JsonNode? value, string path, DocumentChecks c)
    {
        if (f.Computed && f.Kind != FieldKind.Table) return;
        if (f.Kind == FieldKind.Table)
        {
            var rows = value as JsonArray;
            if (f.Computed) return;
            if (rows is null || rows.Count == 0)
            {
                if (f.Required) c.Miss(path, f.Label, $"{f.Label}: add at least one row.");
                return;
            }
            for (var i = 0; i < rows.Count; i++)
            {
                if (rows[i] is not JsonObject row) { c.Error($"{path}[{i}]", "invalid_row", $"{f.Label} row {i + 1} is not valid."); continue; }
                foreach (var col in f.Columns ?? Array.Empty<FieldDef>()) CheckField(col with { Label = $"{f.Label} row {i + 1}: {col.Label}" }, row[col.Key], $"{path}[{i}].{col.Key}", c);
            }
            return;
        }
        if (DocJson.Empty(value))
        {
            if (f.Required) c.Miss(path, f.Label);
            return;
        }
        switch (f.Kind)
        {
            case FieldKind.Number:
            case FieldKind.Integer:
                var n = DocJson.Dec(value);
                if (n is null) c.Error(path, "not_a_number", $"{f.Label} must be a number.");
                else if (f.Kind == FieldKind.Integer && n != decimal.Truncate(n.Value)) c.Error(path, "not_an_integer", $"{f.Label} must be a whole number.");
                else if (n < 0) c.Error(path, "negative", $"{f.Label} can't be negative.");
                break;
            case FieldKind.Date:
                if (DocJson.Date(value) is null) c.Error(path, "not_a_date", $"{f.Label} must be a date (yyyy-MM-dd).");
                break;
            case FieldKind.Select:
                if (f.Options is { } opts && !opts.Contains(DocJson.Str(value))) c.Error(path, "not_an_option", $"{f.Label} must be one of: {string.Join(", ", opts)}.");
                break;
            case FieldKind.Text:
            case FieldKind.TextArea:
                if ((DocJson.Str(value)?.Length ?? 0) > (f.Kind == FieldKind.Text ? 300 : 4000)) c.Error(path, "too_long", $"{f.Label} is too long.");
                break;
        }
    }

    private static void Rules(DocumentTypeDef type, JsonObject d, DateOnly today, DocumentChecks c)
    {
        decimal? D(JsonNode? n) => DocJson.Dec(n);
        string? S(JsonNode? n) => DocJson.Str(n);
        switch (type.Code)
        {
            case "store.grn":
            {
                var rows = DocJson.Rows(d, "items").OfType<JsonObject>().ToList();
                for (var i = 0; i < rows.Count; i++)
                {
                    var r = rows[i];
                    var rec = D(r["receivedQty"]); var acc = D(r["acceptedQty"]); var rej = D(r["rejectedQty"]) ?? 0; var ord = D(r["orderedQty"]);
                    if (rec is { } rv && acc is { } av)
                    {
                        if (av > rv) c.Error($"items[{i}].acceptedQty", "accepted_exceeds_received", $"Row {i + 1}: accepted ({av}) is more than received ({rv}).");
                        else if (av + rej != rv) c.Error($"items[{i}].rejectedQty", "quantities_dont_add_up", $"Row {i + 1}: accepted + rejected ({av + rej}) must equal received ({rv}).");
                    }
                    if (ord is { } o && rec is { } r2 && r2 > o) c.Warn($"items[{i}].receivedQty", "over_receipt", $"Row {i + 1}: received ({r2}) is more than ordered ({o}).");
                    if (acc is 0) c.Warn($"items[{i}].acceptedQty", "nothing_accepted", $"Row {i + 1}: nothing accepted; no stock will be added.");
                }
                DuplicateCodes(rows, "items", "itemCode", c, error: true);
                if (DocJson.Date(d["receivedOn"]) is { } on && on > today) c.Error("receivedOn", "future_date", "Received on can't be in the future.");
                RollRules(d, rows, "acceptedQty", isReceipt: true, c);
                break;
            }
            case "store.requisition":
            case "store.issue":
            {
                var rows = DocJson.Rows(d, "items").OfType<JsonObject>().ToList();
                for (var i = 0; i < rows.Count; i++)
                    if (D(rows[i]["quantity"]) is 0) c.Error($"items[{i}].quantity", "zero_quantity", $"Row {i + 1}: quantity must be more than zero.");
                DuplicateCodes(rows, "items", "itemCode", c, error: type.Code == "store.issue");
                if (type.Code == "store.issue" && DocJson.Date(d["issuedOn"]) is { } on && on > today) c.Error("issuedOn", "future_date", "Issued on can't be in the future.");
                if (type.Code == "store.issue" && S(d["requisitionReference"]) is null)
                    c.Warn("requisitionReference", "no_requisition", "No requisition referenced: the issue can't be checked against a request.");
                if (type.Code == "store.issue") RollRules(d, rows, "quantity", isReceipt: false, c);
                break;
            }
            case "hr.leave":
            {
                if (DocJson.Date(d["fromDate"]) is { } f && DocJson.Date(d["toDate"]) is { } t && t < f) c.Error("toDate", "date_order", "To must be on or after From.");
                break;
            }
            case "qc.aql":
            {
                if (D(d["lotSize"]) is { } lot && lot < 2) c.Error("lotSize", "lot_too_small", "Lot size must be at least 2 pieces.");
                if (S(d["result"]) == "FAIL") c.Warn("result", "aql_failed", "The lot fails the AQL plan.");
                if (D(d["criticalFound"]) is > 0) c.Warn("criticalFound", "critical_found", "Critical defects found: the lot is rejected regardless of the AQL.");
                break;
            }
            case "qc.capa":
            {
                if (DocJson.Date(d["dueDate"]) is { } due && due < today && S(d["status"]) != "CLOSED")
                    c.Warn("dueDate", "overdue", $"The action was due on {due:yyyy-MM-dd} and is not closed.");
                if (S(d["status"]) == "CLOSED" && S(d["verification"]) is null)
                    c.Miss("verification", "Verification of effectiveness", "A closed CAPA needs its verification of effectiveness.");
                break;
            }
            case "procurement.supplier_po":
            case "procurement.pi":
            case "accounts.supplier_bill":
            {
                var table = type.Code == "procurement.supplier_po" ? "items" : "lines";
                var rows = DocJson.Rows(d, table).OfType<JsonObject>().ToList();
                for (var i = 0; i < rows.Count; i++)
                {
                    if (D(rows[i]["quantity"]) is 0) c.Error($"{table}[{i}].quantity", "zero_quantity", $"Row {i + 1}: quantity must be more than zero.");
                    if (D(rows[i]["unitPrice"]) is 0) c.Error($"{table}[{i}].unitPrice", "zero_price", $"Row {i + 1}: unit price must be more than zero.");
                }
                if (type.Code == "procurement.supplier_po")
                {
                    if (DocJson.Date(d["poDate"]) is { } po && po > today) c.Error("poDate", "future_date", "The PO date can't be in the future.");
                    if (DocJson.Date(d["poDate"]) is { } p && DocJson.Date(d["deliveryDate"]) is { } dd && dd < p)
                        c.Error("deliveryDate", "date_order", "The delivery date must be on or after the PO date.");
                    DuplicateCodes(rows, "items", "itemCode", c, error: false);
                }
                else if (type.Code == "accounts.supplier_bill")
                {
                    if (DocJson.Date(d["billDate"]) is { } bd && bd > today) c.Error("billDate", "future_date", "The bill date can't be in the future.");
                    if (S(d["supplierPoNumber"]) is null) c.Warn("supplierPoNumber", "no_supplier_po", "No supplier PO referenced: the bill can't be matched with an order and the goods received.");
                }
                else
                {
                    if (DocJson.Date(d["piDate"]) is { } pi && pi > today) c.Error("piDate", "future_date", "The PI date can't be in the future.");
                    if (DocJson.Date(d["validUntil"]) is { } v && v < today) c.Warn("validUntil", "pi_expired", $"The PI expired on {v:yyyy-MM-dd}.");
                    if (S(d["supplierPoNumber"]) is null) c.Warn("supplierPoNumber", "no_supplier_po", "No supplier PO referenced: the PI can't be checked against an order.");
                }
                if (S(d["currency"]) is { } cur && !System.Text.RegularExpressions.Regex.IsMatch(cur, "^[A-Za-z]{3}$"))
                    c.Error("currency", "not_a_currency", "Use a 3-letter currency code (e.g. USD, BDT).");
                break;
            }
            case "commercial.export_lc":
            {
                if (D(d["lcValue"]) is { } v && v <= 0) c.Error("lcValue", "zero_amount", "The LC value must be more than zero.");
                if (D(d["tolerancePct"]) is { } t && (t < 0 || t > 10)) c.Error("tolerancePct", "tolerance_range", "Tolerance must be 0–10 %.");
                if (D(d["presentationDays"]) is { } pd && (pd < 1 || pd > 45)) c.Error("presentationDays", "presentation_range", "The presentation period must be 1–45 days.");
                var issue = DocJson.Date(d["issueDate"]); var ship = DocJson.Date(d["latestShipmentDate"]); var exp = DocJson.Date(d["expiryDate"]);
                if (issue is { } i && i > today) c.Error("issueDate", "future_date", "The issue date can't be in the future.");
                if (issue is { } a && ship is { } b && b < a) c.Error("latestShipmentDate", "date_order", "The latest shipment date must be after the issue date.");
                if (ship is { } s2 && exp is { } e2 && e2 < s2) c.Error("expiryDate", "date_order", "The expiry must be on or after the latest shipment date.");
                if (exp is { } e3 && e3 < today) c.Warn("expiryDate", "lc_expired", $"The LC expired on {e3:yyyy-MM-dd}.");
                else if (ship is { } s3 && s3 < today) c.Warn("latestShipmentDate", "shipment_date_passed", $"The latest shipment date ({s3:yyyy-MM-dd}) has passed: ask for an amendment before shipping.");
                CurrencyRule(d, c);
                break;
            }
            case "commercial.btb_lc":
            {
                if (D(d["value"]) is { } v && v <= 0) c.Error("value", "zero_amount", "The LC value must be more than zero.");
                if (DocJson.Date(d["openingDate"]) is { } o && o > today) c.Error("openingDate", "future_date", "The opening date can't be in the future.");
                if (D(d["maturityDays"]) is { } m && (m < 0 || m > 360)) c.Error("maturityDays", "maturity_range", "Maturity must be 0–360 days.");
                CurrencyRule(d, c);
                break;
            }
            case "commercial.ud":
            {
                if (D(d["garmentQuantity"]) is 0) c.Error("garmentQuantity", "zero_quantity", "Garments to export must be more than zero.");
                var rows = DocJson.Rows(d, "materials").OfType<JsonObject>().ToList();
                for (var i = 0; i < rows.Count; i++)
                    if (D(rows[i]["quantity"]) is 0) c.Error($"materials[{i}].quantity", "zero_quantity", $"Row {i + 1}: quantity must be more than zero.");
                break;
            }
            case "commercial.exp":
            {
                if (D(d["invoiceValue"]) is { } v && v <= 0) c.Error("invoiceValue", "zero_amount", "The invoice value must be more than zero.");
                if (DocJson.Date(d["expDate"]) is { } e && e > today) c.Error("expDate", "future_date", "The EXP date can't be in the future.");
                CurrencyRule(d, c);
                break;
            }
            case "commercial.bank_submission":
            {
                if (D(d["billValue"]) is { } b && b <= 0) c.Error("billValue", "zero_amount", "The bill value must be more than zero.");
                var sub = DocJson.Date(d["submittedOn"]); var real = DocJson.Date(d["realizedOn"]);
                if (sub is { } s && s > today) c.Error("submittedOn", "future_date", "Submitted on can't be in the future.");
                if (sub is { } s2 && real is { } r && r < s2) c.Error("realizedOn", "date_order", "Proceeds can't be realized before the documents were submitted.");
                if (real is not null && D(d["realizedAmount"]) is null) c.Miss("realizedAmount", "Realized amount", "Enter the amount realized.");
                if (D(d["shortfall"]) is > 0) c.Warn("realizedAmount", "short_realization", $"{D(d["shortfall"])} less than the bill value was realized.");
                if (S(d["discrepancies"]) is not null) c.Warn("discrepancies", "bank_discrepancy", "The bank noted discrepancies: payment depends on the buyer accepting them.");
                CurrencyRule(d, c);
                break;
            }
            case "store.gate_pass":
            {
                var rows = DocJson.Rows(d, "items").OfType<JsonObject>().ToList();
                var returnable = S(d["passType"]) == "RETURNABLE" && S(d["direction"]) == "OUT";
                for (var i = 0; i < rows.Count; i++)
                {
                    if (D(rows[i]["quantity"]) is 0) c.Error($"items[{i}].quantity", "zero_quantity", $"Row {i + 1}: quantity must be more than zero.");
                    if (D(rows[i]["returnedQty"]) is { } back && D(rows[i]["quantity"]) is { } q && back > q)
                        c.Error($"items[{i}].returnedQty", "returned_exceeds_sent", $"Row {i + 1}: more returned ({back}) than went out ({q}).");
                    if (!returnable && D(rows[i]["returnedQty"]) is > 0)
                        c.Error($"items[{i}].returnedQty", "not_returnable", $"Row {i + 1}: only a returnable outgoing pass records returns.");
                }
                if (DocJson.Date(d["passDate"]) is { } pd && pd > today.AddDays(1)) c.Error("passDate", "future_date", "A gate pass is for today or tomorrow at the latest.");
                if (returnable)
                {
                    if (DocJson.Date(d["expectedReturnDate"]) is not { } back) c.Miss("expectedReturnDate", "Expected back by", "A returnable pass needs the date the goods are due back.");
                    else if (DocJson.Date(d["passDate"]) is { } p && back < p) c.Error("expectedReturnDate", "date_order", "Expected back by must be on or after the pass date.");
                    else if (back < today && D(d["outstanding"]) is > 0) c.Warn("expectedReturnDate", "return_overdue", $"{D(d["outstanding"])} still out; it was due back on {back:yyyy-MM-dd}.");
                }
                if (d["checkedAtGate"] is JsonValue v && v.TryGetValue<bool>(out var checkedAtGate) && checkedAtGate && S(d["checkedBy"]) is null)
                    c.Miss("checkedBy", "Checked by", "Say who checked the goods at the gate.");
                break;
            }
            case "compliance.license":
            {
                var issued = DocJson.Date(d["issuedOn"]); var expires = DocJson.Date(d["expiresOn"]);
                if (issued is { } i && i > today) c.Error("issuedOn", "future_date", "Issued on can't be in the future.");
                if (issued is { } a && expires is { } b && b < a) c.Error("expiresOn", "date_order", "The expiry must be after the issue date.");
                if (expires is { } e)
                {
                    var left = e.DayNumber - today.DayNumber;
                    d["daysLeft"] = left;
                    d["status"] = left < 0 ? "EXPIRED" : left <= 30 ? "DUE SOON" : "VALID";
                    if (left < 0) c.Warn("expiresOn", "license_expired", $"This license expired on {e:yyyy-MM-dd}.");
                    else if (left <= 30) c.Warn("expiresOn", "license_due_soon", $"This license expires in {left} day(s), on {e:yyyy-MM-dd}: start the renewal.");
                }
                break;
            }
            case "accounts.payment_voucher":
            {
                if (D(d["amount"]) is { } a && a <= 0) c.Error("amount", "zero_amount", "The amount must be more than zero.");
                if (DocJson.Date(d["voucherDate"]) is { } vd && vd > today) c.Error("voucherDate", "future_date", "The voucher date can't be in the future.");
                if (S(d["paymentMethod"]) == "CHEQUE" && S(d["chequeNo"]) is null) c.Miss("chequeNo", "Cheque number", "A cheque payment needs the cheque number.");
                if (S(d["paymentMethod"]) is "BANK_TRANSFER" or "CHEQUE" && S(d["bankAccount"]) is null) c.Miss("bankAccount", "Bank account", "A bank payment needs the account it is paid from.");
                if (S(d["purpose"]) is null) c.Miss("purpose", "Purpose", "Say what the payment is for.");
                if (S(d["currency"]) is { } cur && !System.Text.RegularExpressions.Regex.IsMatch(cur, "^[A-Za-z]{3}$"))
                    c.Error("currency", "not_a_currency", "Use a 3-letter currency code (e.g. USD, BDT).");
                break;
            }
            case "accounts.salary_sheet":
            {
                var rows = DocJson.Rows(d, "rows").OfType<JsonObject>().ToList();
                for (var i = 0; i < rows.Count; i++)
                {
                    if (D(rows[i]["net"]) is < 0) c.Error($"rows[{i}].deductions", "negative_net", $"Row {i + 1}: deductions are more than the gross pay.");
                    if (D(rows[i]["presentDays"]) is > 31) c.Error($"rows[{i}].presentDays", "too_many_days", $"Row {i + 1}: present days can't be more than 31.");
                    if ((D(rows[i]["otHours"]) ?? 0) > 0 && D(rows[i]["otRate"]) is null) c.Warn($"rows[{i}].otRate", "no_ot_rate", $"Row {i + 1}: overtime hours without a rate are not paid.");
                }
                DuplicateCodes(rows, "rows", "workerCode", c, error: true);
                break;
            }
            case "procurement.booking":
            {
                var rows = DocJson.Rows(d, "items").OfType<JsonObject>().ToList();
                for (var i = 0; i < rows.Count; i++)
                {
                    var rq = D(rows[i]["requiredQty"]); var bq = D(rows[i]["bookedQty"]);
                    if (rq is 0) c.Error($"items[{i}].requiredQty", "zero_quantity", $"Row {i + 1}: required quantity must be more than zero.");
                    if (rq is { } r && bq is { } b && b < r)
                        c.Warn($"items[{i}].bookedQty", "under_booked", $"Row {i + 1}: booked ({b}) is less than required ({r}).");
                }
                if (DocJson.Date(d["bookedOn"]) is { } on && on > today) c.Error("bookedOn", "future_date", "Booked on can't be in the future.");
                if (DocJson.Date(d["bookedOn"]) is { } bo && DocJson.Date(d["requiredBy"]) is { } rb && rb < bo)
                    c.Error("requiredBy", "date_order", "Required by must be on or after the booking date.");
                break;
            }
            case "merch.po":
            case "merch.order_sheet":
            {
                if (D(d["breakdownTotal"]) is { } bt && D(d["quantity"]) is { } q && bt != q)
                    c.Warn("breakdown", "breakdown_mismatch", $"The colour × size breakdown totals {bt}, the order quantity is {q}.");
                break;
            }
            case "merch.bom":
            {
                var rows = DocJson.Rows(d, "items").OfType<JsonObject>().ToList();
                for (var i = 0; i < rows.Count; i++)
                {
                    if (D(rows[i]["consumption"]) is 0) c.Error($"items[{i}].consumption", "zero_consumption", $"Row {i + 1}: consumption must be more than zero.");
                    if (D(rows[i]["wastagePct"]) is > 100) c.Error($"items[{i}].wastagePct", "wastage_range", $"Row {i + 1}: wastage must be 0–100 %.");
                }
                break;
            }
            case "merch.costing":
            {
                if (D(d["marginPct"]) is > 100) c.Error("marginPct", "margin_range", "Margin must be 0–100 %.");
                if (D(d["commercialPct"]) is > 100) c.Error("commercialPct", "commercial_range", "Commercial cost must be 0–100 %.");
                if (D(d["quotedPrice"]) is { } quoted && D(d["totalCost"]) is { } cost)
                {
                    var costWithCommercial = cost + (D(d["commercialCost"]) ?? 0);
                    if (quoted < costWithCommercial) c.Warn("quotedPrice", "below_cost", $"The quoted price ({quoted}) is below cost ({Math.Round(costWithCommercial, 4)}).");
                    else if (D(d["fobPrice"]) is { } fob && quoted < fob) c.Warn("quotedPrice", "below_target_margin", $"The quoted price ({quoted}) is below the FOB with the target margin ({Math.Round(fob, 4)}).");
                }
                break;
            }
            case "compliance.audit":
            {
                var rows = DocJson.Rows(d, "findings").OfType<JsonObject>().ToList();
                if (S(d["overallResult"]) == "PASS" && rows.Any(r => S(r["severity"]) == "CRITICAL"))
                    c.Warn("overallResult", "pass_with_critical", "The audit is marked PASS but has critical findings.");
                for (var i = 0; i < rows.Count; i++)
                    if (S(rows[i]["severity"]) is "CRITICAL" or "MAJOR" && S(rows[i]["status"]) != "CLOSED" && S(rows[i]["correctiveAction"]) is null)
                        c.Miss($"findings[{i}].correctiveAction", "Corrective action", $"Finding {i + 1} is {S(rows[i]["severity"])?.ToLowerInvariant()} and open: give its corrective action.");
                break;
            }
            case "compliance.safety":
                if (D(d["notOk"]) is > 0 && S(d["actionsRequired"]) is null) c.Miss("actionsRequired", "Actions required", "Items are not OK: describe the actions required.");
                break;
            case "compliance.training":
                DuplicateCodes(DocJson.Rows(d, "attendees").OfType<JsonObject>().ToList(), "attendees", "workerCode", c, error: true);
                if (DocJson.Date(d["trainingDate"]) is { } td && td > today) c.Warn("trainingDate", "future_date", "The training date is in the future: record it after it took place.");
                break;
            case "commercial.invoice":
            {
                var rows = DocJson.Rows(d, "lines").OfType<JsonObject>().ToList();
                for (var i = 0; i < rows.Count; i++)
                    if (D(rows[i]["quantity"]) is 0) c.Error($"lines[{i}].quantity", "zero_quantity", $"Line {i + 1}: quantity must be more than zero.");
                break;
            }
            case "commercial.packing_list":
            {
                var rows = DocJson.Rows(d, "cartons").OfType<JsonObject>().ToList();
                var ranges = new List<(int Row, decimal From, decimal To)>();
                for (var i = 0; i < rows.Count; i++)
                {
                    var r = rows[i];
                    if (D(r["cartonFrom"]) is { } f && D(r["cartonTo"]) is { } t)
                    {
                        if (t < f) c.Error($"cartons[{i}].cartonTo", "range_order", $"Row {i + 1}: 'carton to' is before 'carton from'.");
                        else ranges.Add((i, f, t));
                    }
                    if (D(r["netKg"]) is { } net && D(r["grossKg"]) is { } gross && gross < net)
                        c.Error($"cartons[{i}].grossKg", "gross_below_net", $"Row {i + 1}: gross weight is below net weight.");
                }
                foreach (var a in ranges)
                    foreach (var b in ranges.Where(b => b.Row > a.Row && b.From <= a.To && a.From <= b.To))
                        c.Error($"cartons[{b.Row}].cartonFrom", "overlapping_cartons", $"Rows {a.Row + 1} and {b.Row + 1} use the same carton numbers.");
                break;
            }
            case "commercial.shipment":
                if (DocJson.Date(d["etd"]) is { } etd && DocJson.Date(d["eta"]) is { } eta && eta < etd) c.Error("eta", "date_order", "ETA can't be before ETD.");
                break;
            case "maintenance.record":
            {
                if (S(d["maintenanceType"]) == "BREAKDOWN")
                {
                    if (S(d["problem"]) is null) c.Miss("problem", "Problem", "A breakdown needs the problem description.");
                    if (S(d["breakdownCause"]) is null) c.Miss("breakdownCause", "Cause of the stoppage", "A breakdown needs the cause of the stoppage (it feeds the downtime register).");
                    if (D(d["downtimeMinutes"]) is null) c.Miss("downtimeMinutes", "Downtime (min)", "A breakdown needs the minutes the machine was stopped.");
                }
                else if (S(d["breakdownCause"]) is not null) c.Warn("breakdownCause", "cause_without_breakdown", "A stoppage cause is only counted for breakdowns.");
                if (D(d["downtimeMinutes"]) is { } dm && dm < 0) c.Error("downtimeMinutes", "negative_downtime", "Downtime can't be negative.");
                if (DocJson.Date(d["maintenanceDate"]) is { } md && md > today) c.Error("maintenanceDate", "future_date", "Record maintenance after it is done: the date can't be in the future.");
                if (DocJson.Date(d["maintenanceDate"]) is { } m2 && DocJson.Date(d["nextDueDate"]) is { } nd && nd <= m2) c.Error("nextDueDate", "date_order", "Next due must be after the maintenance date.");
                var parts = DocJson.Rows(d, "parts").OfType<JsonObject>().ToList();
                for (var i = 0; i < parts.Count; i++)
                    if (D(parts[i]["quantity"]) is { } q && q <= 0) c.Error($"parts[{i}].quantity", "zero_quantity", $"Part {i + 1}: quantity must be more than zero.");
                break;
            }
            case "maintenance.pm_plan":
            {
                var rows = DocJson.Rows(d, "tasks").OfType<JsonObject>().ToList();
                var seen = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var i = 0; i < rows.Count; i++)
                {
                    if (DocJson.Date(rows[i]["lastDoneOn"]) is { } done && done > today)
                        c.Error($"tasks[{i}].lastDoneOn", "future_date", $"Task {i + 1}: last done can't be in the future.");
                    else if (DocJson.Date(rows[i]["nextDueOn"]) is { } due && due < today)
                        c.Warn($"tasks[{i}].nextDueOn", "pm_overdue", $"Task {i + 1}: {S(rows[i]["task"])} on {S(rows[i]["machineCode"])} was due on {due:yyyy-MM-dd}.");
                    if (S(rows[i]["machineCode"]) is not { } m || S(rows[i]["task"]) is not { } t) continue;
                    var key = MaintenancePlan.TaskKey(m, t);
                    if (seen.TryGetValue(key, out var first)) c.Error($"tasks[{i}].task", "duplicate_task", $"Tasks {first + 1} and {i + 1} are the same task on {m}.");
                    else seen[key] = i;
                }
                break;
            }
            case "hr.appointment_letter":
            {
                foreach (var k in new[] { "basic", "houseRent", "medical", "conveyance", "food" })
                    if (D(d[k]) is < 0) c.Error(k, "negative_amount", "Amounts can't be negative.");
                if (D(d["basic"]) is { } basic && D(d["houseRent"]) is { } rent && rent < basic * HrStandards.MinHouseRentShare)
                    c.Warn("houseRent", "house_rent_low", $"House rent ({rent}) is less than half of the basic ({basic}).");
                if (D(d["gross"]) is { } gross && gross < HrStandards.MinimumGross)
                    c.Warn("gross", "below_minimum_wage", $"The gross wage ({gross}) is below the garment-sector minimum wage ({HrStandards.MinimumGross}).");
                if (D(d["probationMonths"]) is { } pm && (pm < 0 || pm > HrStandards.MaxProbationMonths))
                    c.Warn("probationMonths", "probation_range", $"Probation is usually 0–{HrStandards.MaxProbationMonths} months.");
                if (DocJson.Date(d["issueDate"]) is { } iss && iss > today) c.Error("issueDate", "future_date", "The issue date can't be in the future.");
                break;
            }
            case "hr.id_card":
                if (DocJson.Date(d["issueDate"]) is { } i1 && DocJson.Date(d["validUntil"]) is { } v1 && v1 <= i1) c.Error("validUntil", "date_order", "Valid until must be after the issue date.");
                if (DocJson.Date(d["issueDate"]) is { } i2 && i2 > today) c.Error("issueDate", "future_date", "The issue date can't be in the future.");
                break;
            case "hr.service_book":
            {
                if (DocJson.Date(d["dateOfBirth"]) is { } dob && dob >= today) c.Error("dateOfBirth", "future_date", "The date of birth must be in the past.");
                var wages = DocJson.Rows(d, "wageHistory").OfType<JsonObject>().ToList();
                for (var i = 0; i < wages.Count; i++)
                {
                    if (D(wages[i]["basic"]) is { } b && D(wages[i]["gross"]) is { } g && g < b) c.Error($"wageHistory[{i}].gross", "gross_below_basic", $"Row {i + 1}: gross is below basic.");
                    if (i > 0 && DocJson.Date(wages[i]["effectiveFrom"]) is { } cur && DocJson.Date(wages[i - 1]["effectiveFrom"]) is { } prev && cur <= prev)
                        c.Error($"wageHistory[{i}].effectiveFrom", "date_order", $"Row {i + 1}: list the wage history oldest first.");
                    if (i > 0 && D(wages[i]["gross"]) is { } g2 && D(wages[i - 1]["gross"]) is { } g1 && g2 < g1)
                        c.Warn($"wageHistory[{i}].gross", "wage_reduced", $"Row {i + 1}: the gross wage went down ({g1} to {g2}); give the reason.");
                }
                break;
            }
            case "compliance.fire_drill":
            {
                var alarm = TimeRule(d, "alarmTime", "alarmTime", "Alarm", c);
                var clear = TimeRule(d, "allClearTime", "allClearTime", "Everyone out", c);
                if (alarm is { } a && clear is { } b && b < a) c.Error("allClearTime", "time_order", "Everyone out can't be before the alarm.");
                var drill = DocJson.Date(d["drillDate"]);
                if (drill is { } dd && dd > today) c.Error("drillDate", "future_date", "Record the drill after it took place.");
                if (D(d["peopleCounted"]) is { } counted && D(d["peopleInside"]) is { } inside && counted > inside)
                    c.Error("peopleCounted", "more_counted_than_inside", $"{counted} counted at the assembly point but {inside} were inside.");
                var slow = D(d["evacuationMinutes"]) is { } m && m > FireDrill.Target(D(d["targetMinutes"]));
                if (slow) c.Warn("evacuationMinutes", "evacuation_slow", $"Evacuation took {D(d["evacuationMinutes"])} min, the target is {FireDrill.Target(D(d["targetMinutes"]))} min.");
                var missingPeople = D(d["peopleInside"]) is { } pi && D(d["peopleCounted"]) is { } pc && pc < pi ? pi - pc : 0;
                if (missingPeople > 0) c.Warn("peopleCounted", "people_unaccounted", $"{missingPeople} people were not accounted for at the assembly point.");
                if ((slow || missingPeople > 0) && S(d["correctiveActions"]) is null)
                    c.Miss("correctiveActions", "Corrective actions", "The drill found a problem: give the corrective actions.");
                if (DocJson.Date(d["nextDrillDue"]) is { } next && drill is { } d0)
                {
                    if (next <= d0) c.Error("nextDrillDue", "date_order", "The next drill must be after this one.");
                    else if (next > d0.AddMonths(FireDrill.MaxIntervalMonths)) c.Warn("nextDrillDue", "next_drill_late", $"The next drill is more than {FireDrill.MaxIntervalMonths} months away.");
                }
                break;
            }
            case "commercial.lc_amendment":
            {
                if (LcAmendments.ChangesNothing(d)) c.Miss("otherChanges", "Changes", "Give at least one change the amendment makes.");
                if (DocJson.Date(d["amendmentDate"]) is { } ad && ad > today) c.Error("amendmentDate", "future_date", "The amendment date can't be in the future.");
                if (D(d["newLcValue"]) is { } v && v <= 0) c.Error("newLcValue", "zero_amount", "The LC value must be more than zero.");
                if (D(d["newTolerancePct"]) is { } t && (t < 0 || t > 10)) c.Error("newTolerancePct", "tolerance_range", "Tolerance must be 0–10 %.");
                if (D(d["newPresentationDays"]) is { } pd && (pd < 1 || pd > 45)) c.Error("newPresentationDays", "presentation_range", "The presentation period must be 1–45 days.");
                if (DocJson.Date(d["newLatestShipmentDate"]) is { } ls && DocJson.Date(d["newExpiryDate"]) is { } ex && ex < ls)
                    c.Error("newExpiryDate", "date_order", "The expiry must be on or after the latest shipment date.");
                if (S(d["acceptance"]) == LcAmendments.Pending)
                    c.Warn("acceptance", "amendment_pending", "Until the factory accepts the amendment, the LC's earlier terms apply.");
                break;
            }
            case "commercial.bill_of_exchange":
            {
                if (D(d["amount"]) is { } amt && amt <= 0) c.Error("amount", "zero_amount", "The amount must be more than zero.");
                if (DocJson.Date(d["billDate"]) is { } bd && bd > today) c.Error("billDate", "future_date", "The bill date can't be in the future.");
                var usance = D(d["usanceDays"]);
                if (S(d["tenor"]) == "USANCE" && usance is null) c.Miss("usanceDays", "Usance (days)", "A usance bill needs the number of days.");
                if (usance is { } u && (u < 1 || u > 360)) c.Error("usanceDays", "usance_range", "Usance must be 1–360 days.");
                if (S(d["tenor"]) == "AT_SIGHT" && usance is > 0) c.Warn("usanceDays", "sight_with_usance", "A sight bill has no usance days.");
                CurrencyRule(d, c);
                break;
            }
            case "procurement.supplier":
                if (S(d["email"]) is { } mail && !System.Text.RegularExpressions.Regex.IsMatch(mail, @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
                    c.Error("email", "not_an_email", "This is not an email address.");
                CurrencyRule(d, c);
                if (S(d["status"]) is SupplierList.OnHold or SupplierList.Blacklisted && S(d["remarks"]) is null)
                    c.Miss("remarks", "Remarks", "Say why the supplier is on hold or blacklisted.");
                break;
            case "merch.sample":
            {
                var status = S(d["buyerStatus"]);
                var sent = DocJson.Date(d["sentOn"]); var decided = DocJson.Date(d["decisionOn"]);
                if (sent is { } s1 && s1 > today) c.Error("sentOn", "future_date", "Sent on can't be in the future.");
                if (status is not null && status != SampleTracking.Pending && decided is null) c.Miss("decisionOn", "Decided on", "Give the day the buyer decided.");
                if (status == SampleTracking.Pending && decided is not null) c.Error("decisionOn", "decision_while_pending", "A pending sample has no decision date.");
                if (sent is { } s2 && decided is { } d2 && d2 < s2) c.Error("decisionOn", "date_order", "The buyer can't decide before the sample was sent.");
                if (decided is { } d3 && d3 > today) c.Error("decisionOn", "future_date", "Decided on can't be in the future.");
                if (status is SampleTracking.Rejected or SampleTracking.ApprovedWithComments && S(d["buyerComments"]) is null)
                    c.Miss("buyerComments", "Buyer's comments", "Record the buyer's comments: they say what to change.");
                if (status == SampleTracking.Pending && DocJson.Date(d["replyDueBy"]) is { } due && due < today)
                    c.Warn("replyDueBy", "reply_overdue", $"The buyer's reply was due on {due:yyyy-MM-dd}: follow up.");
                if (D(d["round"]) is < 1) c.Error("round", "round_range", "The submission number starts at 1.");
                break;
            }
            case "qc.fabric_inspection":
            {
                var rows = DocJson.Rows(d, "rolls").OfType<JsonObject>().ToList();
                for (var i = 0; i < rows.Count; i++)
                {
                    var r = rows[i];
                    foreach (var k in new[] { "points1", "points2", "points3", "points4" })
                        if (D(r[k]) is < 0) c.Error($"rolls[{i}].{k}", "negative_count", $"Roll row {i + 1}: a defect count can't be negative.");
                    if (D(r["actualLengthYd"]) is <= 0) c.Error($"rolls[{i}].actualLengthYd", "zero_length", $"Roll row {i + 1}: the inspected length must be more than zero.");
                    if (D(r["cuttableWidthIn"]) is <= 0) c.Error($"rolls[{i}].cuttableWidthIn", "zero_width", $"Roll row {i + 1}: the cuttable width must be more than zero.");
                    if (D(r["actualLengthYd"]) is { } len && D(r["ticketLengthYd"]) is { } tl && len < tl)
                        c.Warn($"rolls[{i}].actualLengthYd", "short_length", $"Roll {S(r["rollNumber"]) ?? (i + 1).ToString(CultureInfo.InvariantCulture)}: {len} yd measured, the ticket says {tl} yd.");
                    if (D(r["cuttableWidthIn"]) is { } w && D(r["ticketWidthIn"]) is { } tw && w < tw)
                        c.Warn($"rolls[{i}].cuttableWidthIn", "short_width", $"Roll {S(r["rollNumber"]) ?? (i + 1).ToString(CultureInfo.InvariantCulture)}: cuttable width {w} in, the ticket says {tw} in.");
                    if (S(r["result"]) == "FAIL")
                        c.Warn($"rolls[{i}].pointsPer100", "roll_failed", $"Roll {S(r["rollNumber"]) ?? (i + 1).ToString(CultureInfo.InvariantCulture)}: {D(r["pointsPer100"])} points / 100 sq yd is above the limit.");
                }
                DuplicateCodes(rows, "rolls", "rollNumber", c, error: true);
                if (D(d["acceptLimit"]) is <= 0) c.Error("acceptLimit", "limit_range", "The acceptance limit must be more than zero.");
                if (DocJson.Date(d["inspectionDate"]) is { } on && on > today) c.Error("inspectionDate", "future_date", "The inspection date can't be in the future.");
                if (D(d["rollsReceived"]) is { } rec && rows.Count > rec) c.Error("rollsReceived", "more_rolls_than_received", $"{rows.Count} rolls inspected but only {rec} received.");
                if (D(d["inspectedPct"]) is { } pct && pct < FabricInspection.MinSamplePct)
                    c.Warn("rollsReceived", "sample_too_small", $"Only {pct} % of the rolls were inspected; inspect at least {FabricInspection.MinSamplePct} %.");
                if (S(d["lotResult"]) == "FAIL") c.Warn("averagePer100", "lot_failed", $"The lot averages {D(d["averagePer100"])} points / 100 sq yd, above the limit of {FabricInspection.Limit(D(d["acceptLimit"]))}.");
                break;
            }
            case "security.gate_log":
            {
                var rows = DocJson.Rows(d, "movements").OfType<JsonObject>().ToList();
                var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < rows.Count; i++)
                {
                    TimeRule(rows[i], "time", $"movements[{i}].time", $"Row {i + 1}", c);
                    if (D(rows[i]["countedQty"]) is { } q && q < 0) c.Error($"movements[{i}].countedQty", "negative_quantity", $"Row {i + 1}: the count can't be negative.");
                    if (S(rows[i]["passNo"]) is not { } no || S(rows[i]["direction"]) is not { } dir) continue;
                    var key = $"{no}|{dir}";
                    if (seen.TryGetValue(key, out var first)) c.Warn($"movements[{i}].passNo", "logged_twice", $"Rows {first + 1} and {i + 1} both record pass {no} going {dir.ToLowerInvariant()}.");
                    else seen[key] = i;
                }
                break;
            }
            case "security.visitor_log":
            {
                var rows = DocJson.Rows(d, "visitors").OfType<JsonObject>().ToList();
                var cards = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < rows.Count; i++)
                {
                    var tin = TimeRule(rows[i], "timeIn", $"visitors[{i}].timeIn", $"Visitor {i + 1}", c);
                    var tout = TimeRule(rows[i], "timeOut", $"visitors[{i}].timeOut", $"Visitor {i + 1}", c);
                    if (tin is { } a && tout is { } b && b < a) c.Error($"visitors[{i}].timeOut", "time_order", $"Visitor {i + 1}: out ({b:HH:mm}) is before in ({a:HH:mm}).");
                    // A visitor card can be with one visitor still inside at a time.
                    if (S(rows[i]["badgeNo"]) is { } card && tout is null)
                    {
                        if (cards.TryGetValue(card, out var first)) c.Warn($"visitors[{i}].badgeNo", "card_in_use", $"Visitors {first + 1} and {i + 1} both hold card {card} and neither has signed out.");
                        else cards[card] = i;
                    }
                }
                break;
            }
            case "maintenance.spare_requisition":
            {
                var rows = DocJson.Rows(d, "items").OfType<JsonObject>().ToList();
                for (var i = 0; i < rows.Count; i++)
                    if (D(rows[i]["quantity"]) is { } q && q <= 0) c.Error($"items[{i}].quantity", "zero_quantity", $"Row {i + 1}: quantity must be more than zero.");
                DuplicateCodes(rows, "items", "itemCode", c, error: false);
                if (DocJson.Date(d["requestedOn"]) is { } on && on > today) c.Error("requestedOn", "future_date", "Requested on can't be in the future.");
                if (S(d["purpose"]) == "BREAKDOWN" && S(d["machineCode"]) is null) c.Miss("machineCode", "Machine", "Parts for a breakdown need the machine they are for.");
                break;
            }
        }
    }

    /// <summary>Normalised roll identity within a document: lot + roll number (upper-case).</summary>
    public static string RollKey(JsonObject r) => $"{(DocJson.Str(r["lotNumber"]) ?? "").ToUpperInvariant()}|{(DocJson.Str(r["rollNumber"]) ?? "").ToUpperInvariant()}";

    /// <summary>
    /// Roll table checks that need no database: positive quantities, a roll listed once, and on a GRN every roll's item
    /// on the note with the rolls of an item adding up to its accepted quantity (the roll stock must equal the item stock it adds).
    /// Issue notes are checked against roll balances when the document is enriched.
    /// </summary>
    private static void RollRules(JsonObject d, List<JsonObject> items, string qtyKey, bool isReceipt, DocumentChecks c)
    {
        var rolls = DocJson.Rows(d, "rolls").OfType<JsonObject>().ToList();
        if (rolls.Count == 0) return;
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < rolls.Count; i++)
        {
            if (DocJson.Dec(rolls[i]["quantity"]) is { } q && q <= 0) c.Error($"rolls[{i}].quantity", "zero_quantity", $"Roll row {i + 1}: quantity must be more than zero.");
            if (DocJson.Dec(rolls[i]["widthCm"]) is { } w && w <= 0) c.Error($"rolls[{i}].widthCm", "invalid_width", $"Roll row {i + 1}: width must be more than zero.");
            if (DocJson.Str(rolls[i]["rollNumber"]) is null) continue;
            var key = RollKey(rolls[i]);
            if (seen.TryGetValue(key, out var first))
                c.Error($"rolls[{i}].rollNumber", "duplicate_roll", $"Roll rows {first + 1} and {i + 1} are the same roll ({DocJson.Str(rolls[i]["rollNumber"])}).");
            else seen[key] = i;
        }
        if (!isReceipt) return;
        var byItem = items.Where(r => DocJson.Str(r["itemCode"]) is not null)
            .GroupBy(r => DocJson.Str(r["itemCode"])!.ToUpperInvariant())
            .ToDictionary(g => g.Key, g => (Qty: g.Sum(r => DocJson.Dec(r[qtyKey]) ?? 0), Category: DocJson.Str(g.First()["category"])));
        for (var i = 0; i < rolls.Count; i++)
            if (DocJson.Str(rolls[i]["itemCode"])?.ToUpperInvariant() is { } code && !byItem.ContainsKey(code))
                c.Error($"rolls[{i}].itemCode", "roll_item_not_listed", $"Roll row {i + 1}: item {code} is not on this GRN.");
        foreach (var (code, item) in byItem)
        {
            var rolled = rolls.Where(r => string.Equals(DocJson.Str(r["itemCode"]), code, StringComparison.OrdinalIgnoreCase)).ToList();
            if (rolled.Count == 0) continue;
            var sum = rolled.Sum(r => DocJson.Dec(r["quantity"]) ?? 0);
            if (sum != item.Qty)
                c.Error("rolls", "rolls_dont_add_up", $"The rolls of {code} add up to {sum}, but {item.Qty} is accepted: list every accepted roll (and only those).");
            if (item.Category is not null and not "FABRIC")
                c.Warn("rolls", "rolls_not_fabric", $"{code} is not a FABRIC item but is received by roll.");
        }
    }

    /// <summary>A clock time typed as HH:mm (24 h), or null.</summary>
    public static TimeOnly? ParseTime(string? raw) =>
        raw is not null && TimeOnly.TryParseExact(raw.Trim(), new[] { "H:mm", "HH:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;

    /// <summary>A clock time typed as HH:mm (24 h); an error when it is something else.</summary>
    private static TimeOnly? TimeRule(JsonObject row, string key, string path, string what, DocumentChecks c)
    {
        if (DocJson.Str(row[key]) is not { } raw) return null;
        if (TimeOnly.TryParseExact(raw, new[] { "H:mm", "HH:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return t;
        c.Error(path, "not_a_time", $"{what}: write the time as HH:mm (24 h), e.g. 14:30.");
        return null;
    }

    private static void CurrencyRule(JsonObject d, DocumentChecks c)
    {
        if (DocJson.Str(d["currency"]) is { } cur && !System.Text.RegularExpressions.Regex.IsMatch(cur, "^[A-Za-z]{3}$"))
            c.Error("currency", "not_a_currency", "Use a 3-letter currency code (e.g. USD, BDT).");
    }

    private static void DuplicateCodes(List<JsonObject> rows, string table, string key, DocumentChecks c, bool error)
    {
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < rows.Count; i++)
        {
            var code = DocJson.Str(rows[i][key]);
            if (code is null) continue;
            if (seen.TryGetValue(code, out var first))
            {
                var msg = $"Rows {first + 1} and {i + 1} both list {code}.";
                if (error) c.Error($"{table}[{i}].{key}", "duplicate_row", msg); else c.Warn($"{table}[{i}].{key}", "duplicate_row", msg);
            }
            else seen[code] = i;
        }
    }

    /// <summary>
    /// The duplicate-prevention key: the type plus its number field (invoice no., challan no. …),
    /// else plus the period and line for period documents; null when the type allows many.
    /// </summary>
    public static string? DedupKey(DocumentTypeDef type, JsonObject d, DateOnly? from, DateOnly? to, string? lineId)
    {
        if (type.NumberField is { } nf)
        {
            var value = DocJson.Str(d[nf]);
            if (value is null) return null;
            var extra = type.Code == "store.grn" ? "|" + (DocJson.Str(d["supplier"]) ?? "").ToUpperInvariant()
                : type.Code == LcAmendments.TypeCode ? "|" + (DocJson.Str(d["lcNumber"]) ?? "").ToUpperInvariant() : "";
            return $"{type.Code}|{value.ToUpperInvariant()}{extra}";
        }
        if (type.Period == PeriodKind.None || from is null) return null;
        var param = type.Parameters is { Count: > 0 } ps ? "|" + string.Join(",", ps.Select(p => DocJson.Str(d[p.Key]) ?? "ALL")) : "";
        return $"{type.Code}|{from:yyyy-MM-dd}|{(to ?? from):yyyy-MM-dd}|{lineId ?? "*"}{param}";
    }

    /// <summary>Keep only the keys the type defines (top level and table columns), converted to the field's kind; report what was dropped.</summary>
    public static JsonObject Sanitize(DocumentTypeDef type, JsonObject input, bool keepComputed, List<string>? dropped = null)
    {
        var result = new JsonObject();
        foreach (var f in type.Fields.Concat(type.Parameters ?? Array.Empty<FieldDef>()))
        {
            if (f.Computed && !keepComputed && f.Kind != FieldKind.Table) continue;
            if (f.Computed && f.Kind == FieldKind.Table && !keepComputed) continue;
            if (!input.TryGetPropertyValue(f.Key, out var v) || v is null) continue;
            var clean = Coerce(f, v, keepComputed, $"{f.Key}", dropped);
            if (clean is not null) result[f.Key] = clean;
        }
        foreach (var k in input.Select(kv => kv.Key).Where(k => type.Fields.All(f => f.Key != k) && (type.Parameters?.All(p => p.Key != k) ?? true)))
            dropped?.Add(k);
        return result;
    }

    private static JsonNode? Coerce(FieldDef f, JsonNode v, bool keepComputed, string path, List<string>? dropped)
    {
        switch (f.Kind)
        {
            case FieldKind.Table:
            {
                if (v is not JsonArray arr) { dropped?.Add(path); return null; }
                var rows = new JsonArray();
                foreach (var item in arr.Take(2000))
                {
                    if (item is not JsonObject o) continue;
                    var row = new JsonObject();
                    foreach (var col in f.Columns ?? Array.Empty<FieldDef>())
                    {
                        if (col.Computed && !keepComputed) continue;
                        if (o.TryGetPropertyValue(col.Key, out var cv) && cv is not null && Coerce(col, cv, keepComputed, $"{path}.{col.Key}", dropped) is { } c) row[col.Key] = c;
                    }
                    if (row.Count > 0) rows.Add(row);
                }
                return rows;
            }
            case FieldKind.Number:
            case FieldKind.Integer:
            {
                var n = DocJson.Dec(v);
                if (n is null) { if (DocJson.Str(v) is { } raw) return JsonValue.Create(raw); return null; } // kept as typed so validation can name it
                return f.Kind == FieldKind.Integer && n == decimal.Truncate(n.Value) ? JsonValue.Create((long)n.Value) : JsonValue.Create(n.Value);
            }
            case FieldKind.Boolean:
                return DocJson.Str(v) is { } bs ? JsonValue.Create(bs.ToLowerInvariant() is "true" or "yes" or "1" or "y") : null;
            case FieldKind.Date:
            {
                var s = DocJson.Str(v);
                if (s is null) return null;
                return DocJson.Date(v) is { } d ? JsonValue.Create(d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) : JsonValue.Create(s);
            }
            case FieldKind.Select:
            {
                var s = DocJson.Str(v);
                if (s is null) return null;
                var match = f.Options?.FirstOrDefault(o => string.Equals(o, s, StringComparison.OrdinalIgnoreCase) || string.Equals(o.Replace("_", " "), s, StringComparison.OrdinalIgnoreCase));
                return JsonValue.Create(match ?? s);
            }
            default:
            {
                var s = DocJson.Str(v);
                return s is null ? null : JsonValue.Create(s.Length > 4000 ? s[..4000] : s);
            }
        }
    }
}
