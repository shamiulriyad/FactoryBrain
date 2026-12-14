using System.Text.Json.Nodes;
using BunonBrain.Application.ExcelAi.Catalog;
using BunonBrain.Application.ExcelAi.Runtime;
using static BunonBrain.Application.ExcelAi.Skills.SkillValues;

namespace BunonBrain.Application.ExcelAi.Skills;

/// <summary>A key pair: column <see cref="A"/> of the first table matches column <see cref="B"/> of the second.</summary>
public sealed record ReconcileKey(string A, string B);

/// <summary>A compared pair. Numbers: within tolerance when |B − A| ≤ max(<see cref="ToleranceAbs"/>, |A| × <see cref="TolerancePct"/> ÷ 100). Text: equal ignoring case and spaces.</summary>
public sealed record ReconcileCompare(string A, string B, decimal? TolerancePct = null, decimal? ToleranceAbs = null);

/// <summary>
/// Reconciliation of two tables (section 9.3): match rows by keys, then compare values with tolerances.
/// Statuses: MATCHED, MISMATCH, MISSING_IN_A (only in the second table), MISSING_IN_B (only in the first).
/// Rows sharing a key in one table are added up (numbers) before comparing, and the result says how many keys repeat.
/// Default tolerance for numbers is the ruleset's, relative to table A. (The bills' three-way match PO ↔ GRN ↔ bill is
/// the Documents module's own check; this compares any two tables, e.g. a supplier sheet against goods received.)
/// </summary>
public static class Reconciler
{
    public const string Matched = "MATCHED";
    public const string Mismatch = "MISMATCH";
    public const string MissingInA = "MISSING_IN_A";
    public const string MissingInB = "MISSING_IN_B";
    public const int MaxKeys = 4;
    public const int MaxCompares = 6;

    private sealed record Side(string Key, object?[] KeyValues, object?[] Values, int Rows);

    public static SkillOutput Run(SkillTable a, SkillTable b, IReadOnlyList<ReconcileKey> keys, IReadOnlyList<ReconcileCompare> compares, SkillRuleset r)
    {
        if (keys.Count is 0 or > MaxKeys) return SkillOutput.Fail($"Give 1 to {MaxKeys} key column pairs.");
        if (compares.Count > MaxCompares) return SkillOutput.Fail($"Compare at most {MaxCompares} column pairs.");
        var ka = new List<int>(); var kb = new List<int>();
        foreach (var k in keys)
        {
            var (ia, ea) = a.Column(k.A, "key"); if (ea is not null) return SkillOutput.Fail(ea);
            var (ib, eb) = b.Column(k.B, "key"); if (eb is not null) return SkillOutput.Fail(eb);
            ka.Add(ia); kb.Add(ib);
        }
        var ca = new List<int>(); var cb = new List<int>(); var numeric = new List<bool>();
        foreach (var c in compares)
        {
            var (ia, ea) = a.Column(c.A, "compared"); if (ea is not null) return SkillOutput.Fail(ea);
            var (ib, eb) = b.Column(c.B, "compared"); if (eb is not null) return SkillOutput.Fail(eb);
            if (c.TolerancePct is < 0 || c.ToleranceAbs is < 0) return SkillOutput.Fail("Tolerances can't be negative.");
            ca.Add(ia); cb.Add(ib);
            numeric.Add(a.Columns[ia].Type == ColumnTypes.Number && b.Columns[ib].Type == ColumnTypes.Number);
        }

        var (sideA, dupA) = Collect(a, ka, ca, numeric);
        var (sideB, dupB) = Collect(b, kb, cb, numeric);

        var columns = new List<QueryColumn>();
        foreach (var k in keys) columns.Add(Group(k.A, "string", $"Key: {a.Label} column {k.A} = {b.Label} column {k.B}."));
        columns.Add(Field("status", "string", "MATCHED, MISMATCH, MISSING_IN_A (only in B) or MISSING_IN_B (only in A)."));
        for (var i = 0; i < compares.Count; i++)
        {
            var c = compares[i];
            if (numeric[i])
            {
                columns.Add(Metric($"{c.A}_a", null, $"Value of {c.A} in A ({a.Label})."));
                columns.Add(Metric($"{c.B}_b", null, $"Value of {c.B} in B ({b.Label})."));
                columns.Add(Metric($"{c.A}_diff", null, "B − A."));
                columns.Add(Metric($"{c.A}_diff_pct", "%", "(B − A) ÷ A × 100."));
            }
            else
            {
                columns.Add(Field($"{c.A}_a", "string", $"Value of {c.A} in A ({a.Label})."));
                columns.Add(Field($"{c.B}_b", "string", $"Value of {c.B} in B ({b.Label})."));
            }
        }

        var rows = new List<(int Rank, string Key, object?[] Row)>();
        int matched = 0, mismatched = 0, onlyA = 0, onlyB = 0;
        foreach (var key in sideA.Keys.Union(sideB.Keys))
        {
            sideA.TryGetValue(key, out var x); sideB.TryGetValue(key, out var y);
            var row = new List<object?>();
            row.AddRange((x ?? y)!.KeyValues.Select(v => (object?)Text(v)));
            string status;
            if (x is null) { status = MissingInA; onlyB++; }
            else if (y is null) { status = MissingInB; onlyA++; }
            else
            {
                var ok = true;
                for (var i = 0; i < compares.Count; i++)
                {
                    if (numeric[i])
                    {
                        var va = Num(x.Values[i]); var vb = Num(y.Values[i]);
                        if (va is null || vb is null) { ok &= va is null && vb is null; continue; }
                        var allowed = Math.Max(compares[i].ToleranceAbs ?? 0, Math.Abs(va.Value) * (compares[i].TolerancePct ?? (compares[i].ToleranceAbs is null ? r.ReconcileTolerancePct : 0)) / 100m);
                        ok &= Math.Abs(vb.Value - va.Value) <= allowed;
                    }
                    else ok &= Key(x.Values[i]) == Key(y.Values[i]);
                }
                status = ok ? Matched : Mismatch;
                if (ok) matched++; else mismatched++;
            }
            row.Add(status);
            for (var i = 0; i < compares.Count; i++)
            {
                var va = x?.Values[i]; var vb = y?.Values[i];
                if (numeric[i])
                {
                    var na = Num(va); var nb = Num(vb);
                    row.Add(na); row.Add(nb);
                    row.Add(na is not null && nb is not null ? nb - na : null);
                    row.Add(na is { } p && p != 0 && nb is not null ? Round((nb.Value - p) / p * 100m, 2) : null);
                }
                else { row.Add(Text(va)); row.Add(Text(vb)); }
            }
            var rank = status switch { Mismatch => 0, MissingInB => 1, MissingInA => 2, _ => 3 };
            rows.Add((rank, key, row.ToArray()));
        }
        var ordered = rows.OrderBy(x => x.Rank).ThenBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Row).ToList();
        var notes = new List<string>
        {
            $"{matched} matched, {mismatched} with differences, {onlyA} only in A ({a.Label}), {onlyB} only in B ({b.Label}).",
        };
        if (dupA > 0) notes.Add($"{dupA} key(s) repeat in A; their rows were added up before comparing.");
        if (dupB > 0) notes.Add($"{dupB} key(s) repeat in B; their rows were added up before comparing.");
        var table = new ToolTable(columns, ordered, null, ordered.Count, false, 0, notes, null, $"Reconciliation · {a.Label} vs {b.Label}");
        var extra = new JsonObject
        {
            ["skill"] = "reconciliation",
            ["a"] = a.Label, ["b"] = b.Label,
            ["rowsA"] = a.Rows.Count, ["rowsB"] = b.Rows.Count,
            ["matched"] = matched, ["mismatched"] = mismatched, ["missingInA"] = onlyB, ["missingInB"] = onlyA,
            ["duplicateKeysA"] = dupA, ["duplicateKeysB"] = dupB,
            ["defaultTolerancePct"] = r.ReconcileTolerancePct,
            ["ruleset"] = r.ToJson(),
        };
        return new SkillOutput(table, extra);
    }

    private static (Dictionary<string, Side> Sides, int Duplicates) Collect(SkillTable t, IReadOnlyList<int> keyIdx, IReadOnlyList<int> cmpIdx, IReadOnlyList<bool> numeric)
    {
        var map = new Dictionary<string, Side>(StringComparer.Ordinal);
        var dups = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in t.Rows)
        {
            var kv = keyIdx.Select(i => r[i]).ToArray();
            if (kv.All(v => string.IsNullOrWhiteSpace(Text(v)))) continue; // blank rows have no key
            var key = string.Join("\u001f", kv.Select(Key));
            var vals = cmpIdx.Select(i => r[i]).ToArray();
            if (map.TryGetValue(key, out var s))
            {
                dups.Add(key);
                var merged = s.Values.ToArray();
                for (var i = 0; i < merged.Length; i++)
                    if (numeric[i]) merged[i] = Num(merged[i]) is { } p && Num(vals[i]) is { } q ? p + q : Num(merged[i]) ?? Num(vals[i]);
                map[key] = s with { Values = merged, Rows = s.Rows + 1 };
            }
            else map[key] = new Side(key, kv, vals, 1);
        }
        return (map, dups.Count);
    }
}
