using BunonBrain.Application.Access;
using BunonBrain.Application.Analytics;
using BunonBrain.Application.Documents;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Merchandising;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static BunonBrain.Infrastructure.Analytics.ModuleContext;

namespace BunonBrain.Infrastructure.Analytics;

/// <summary>Buyer orders and their milestones.</summary>
internal sealed class MerchandisingModule : IAnalyticsModule
{
    public ModuleDefinition Definition { get; } = new("merchandising", "Merchandising", "Commercial",
        "Which buyers the order book depends on, what ships when, and whether milestones are met.",
        new[] { Permissions.MerchandisingView }, new[] { ModuleFilters.Buyer },
        new[] { new ModuleRecordKind("orders", "Buyer orders"), new ModuleRecordKind("milestones", "Milestones") }, "/app/merchandising");

    private static IQueryable<MerchOrder> Orders(BunonBrainDbContext db, ModuleContext c)
    {
        var q = MerchSupport.Visible(db, c.Caller, c.FactoryId).AsNoTracking();
        if (c.Buyer is { } b) { var key = MerchSupport.BuyerKey(b); q = q.Where(o => o.BuyerKey == key); }
        return q;
    }

    public async Task<ModuleResult> BuildAsync(ModuleContext c)
    {
        var ct = c.Ct;
        var r = c.Round();
        var ordersT = r.Run(db => Orders(db, c).OrderByDescending(o => o.CreatedAt).Take(RowCap)
            .Select(o => new { o.Id, o.BuyerOrderNumber, o.Buyer, o.BuyerKey, o.Quantity, o.UnitPrice, o.Currency, o.DeliveryDate, o.Status, o.CreatedAt }).ToListAsync(ct));
        var milestonesT = r.Run(db => (from m in db.MerchMilestones.AsNoTracking()
                                       join o in Orders(db, c) on m.OrderId equals o.Id
                                       where o.Status != MerchOrderStatus.Cancelled
                                       orderby m.DueDate descending
                                       select new { m.Name, m.DueDate, m.Status, m.CompletedOn, o.BuyerOrderNumber, o.Buyer }).Take(RowCap).ToListAsync(ct));
        await Task.WhenAll(ordersT, milestonesT);

        var orders = c.Capped(ordersT.Result, "orders");
        var active = orders.Where(o => o.Status == MerchOrderStatus.Active).ToList();
        var created = orders.Select(o => c.Local(o.CreatedAt)).ToList();
        var (now, old) = (created.Count(c.InPeriod), created.Count(c.InPrev));
        var milestones = c.Capped(milestonesT.Result, "milestones");
        var due = milestones.Where(m => c.InPeriod(m.DueDate) && m.DueDate <= c.Today && m.Status != MerchMilestoneStatus.Waived).ToList();
        var dueOld = milestones.Where(m => c.InPrev(m.DueDate) && m.DueDate <= c.Today && m.Status != MerchMilestoneStatus.Waived).ToList();
        string State(MerchMilestoneStatus s, DateOnly on, DateOnly? done) => s == MerchMilestoneStatus.Done ? done is { } d && d > on ? "Done late" : "Done on time" : on < c.Today ? "Overdue" : "Due today";
        var states = due.Select(m => (m, State: State(m.Status, m.DueDate, m.CompletedOn))).ToList();
        var overdue = milestones.Where(m => m.Status == MerchMilestoneStatus.Pending && m.DueDate < c.Today).ToList();

        var kpis = new List<ModuleKpi>
        {
            ModuleKpi.Of("merch.active", "Active buyer orders", orders.Count == 0 ? null : active.Count, "orders", "Buyer orders with status Active, now.", note: orders.Count == 0 ? null : $"{active.Sum(o => (double)(o.Quantity ?? 0)):N0} pieces"),
            ModuleKpi.Of("merch.new", "New orders", now, "orders", "Buyer orders entered in the period.", c.Before(old, old > 0), ModuleKpi.Up),
            ModuleKpi.Ratio("merch.milestones", "Milestones met on time", states.Count(x => x.State == "Done on time"), states.Count, "Milestones completed by their due date ÷ milestones that were due in the period × 100 (waived ones left out).",
                dueOld.Count(m => State(m.Status, m.DueDate, m.CompletedOn) == "Done on time"), dueOld.Count, ModuleKpi.Up),
            ModuleKpi.Of("merch.overdue", "Overdue milestones", milestones.Count == 0 ? null : overdue.Count, "milestones", "Milestones still pending after their due date, now.", better: ModuleKpi.Down),
        };
        var priced = active.Where(o => o is { Quantity: not null, UnitPrice: not null, Currency: not null }).ToList();
        foreach (var g in priced.GroupBy(o => o.Currency!.ToUpperInvariant()).OrderByDescending(g => g.Count()).Take(3))
            kpis.Add(ModuleKpi.Of($"merch.value.{g.Key}", $"Order book ({g.Key})", (double)g.Sum(o => o.Quantity!.Value * o.UnitPrice!.Value), g.Key, "Quantity × unit price of the active orders in this currency, now. Currencies are never added together.",
                note: $"{g.Count()} orders with a price"));
        var trend = c.Count("merch-new", "New buyer orders", "orders", "Buyer orders by the day they were entered.", "New orders", created);
        if (c.Headline) return new ModuleResult(kpis, new[] { trend });

        var buyers = active.GroupBy(o => o.BuyerKey).Select(g => (Key: g.Key, Name: g.First().Buyer, Rows: g.ToList())).OrderByDescending(g => g.Rows.Sum(o => (double)(o.Quantity ?? 0))).ToList();
        var top = buyers.Take(6).ToList();
        var months = active.Where(o => o.DeliveryDate is not null).Select(o => new DateOnly(o.DeliveryDate!.Value.Year, o.DeliveryDate.Value.Month, 1)).Distinct().OrderBy(m => m).ToList();
        var charts = new List<ModuleChart>
        {
            StackedBy("merch-delivery", "Pieces to deliver by month", "pieces", "Pieces of active orders by the month of their delivery date and the buyer.", top.Select(b => new ModuleSeries(b.Key, b.Name)).ToList(),
                months.Select(m => (m.ToString("yyyy-MM"), Grains.Label(m, Grains.Month), (IReadOnlyDictionary<string, double?>)top.ToDictionary(b => b.Key,
                    b => (double?)b.Rows.Where(o => o.DeliveryDate is { } d && d.Year == m.Year && d.Month == m.Month).Sum(o => (double)(o.Quantity ?? 0)))))) with { Wide = true },
            Donut("merch-buyers", "Share of the order book", "pieces", "Pieces of active orders per buyer.", buyers.Select(b => (b.Name, b.Name, b.Rows.Sum(o => (double)(o.Quantity ?? 0)))), drill: ModuleFilters.Buyer),
            Donut("merch-status", "Orders by status", "orders", "All buyer orders in scope by their status now.", Tally(orders.Select(o => o.Status.ToString()))),
            trend,
            c.Breakdown("merch-milestones", "Milestones due", "milestones", "Milestones by their due date and how they ended.", states.Select(x => (x.m.DueDate, x.State, 1.0)), x => x),
            Bars("merch-late", "Where milestones slip", "milestones", "Milestones due in the period that were late or are overdue, by name.", Names(states.Where(x => x.State is "Done late" or "Overdue").Select(x => x.m.Name))),
        };
        foreach (var g in priced.GroupBy(o => o.Currency!.ToUpperInvariant()).OrderByDescending(g => g.Count()).Take(2))
            charts.Add(Bars($"merch-value-{g.Key.ToLowerInvariant()}", $"Order value by buyer ({g.Key})", g.Key, "Quantity × unit price of active orders in this currency.", g.GroupBy(o => o.BuyerKey).Select(x => (x.First().Buyer, x.First().Buyer, (double)x.Sum(o => o.Quantity!.Value * o.UnitPrice!.Value))), ModuleFilters.Buyer));
        var table = new ModuleTable("overdue", "Overdue milestones", new[] { "Order", "Buyer", "Milestone", "Due", "Days overdue" },
            overdue.OrderBy(m => m.DueDate).Take(100).Select(m => Cells(m.BuyerOrderNumber, m.Buyer, m.Name, m.DueDate, c.Today.DayNumber - m.DueDate.DayNumber)).ToList());
        return new ModuleResult(kpis, charts, new[] { table }, null, new[]
        {
            "The order book shows the situation now; the period applies to new orders and milestones.",
            "Shipment dates aren't recorded on buyer orders, so on-time shipment can't be measured.",
        });
    }

    public async Task<ModuleRecordsDto?> RecordsAsync(ModuleContext c, string kind, int page, int size)
    {
        var db = c.Db;
        if (kind == "orders")
        {
            var q = Orders(db, c);
            var total = await q.CountAsync(c.Ct);
            var rows = await q.OrderByDescending(o => o.CreatedAt).ThenBy(o => o.Id).Skip((page - 1) * size).Take(size).ToListAsync(c.Ct);
            return new ModuleRecordsDto(kind, "Buyer orders", new[] { "Reference", "Buyer", "Buyer order", "Style", "Quantity", "Delivery", "Unit price", "Currency", "Status" },
                rows.Select(o => new ModuleRecord(Cells(o.Reference, o.Buyer, o.BuyerOrderNumber, o.StyleRef, o.Quantity, o.DeliveryDate, o.UnitPrice, o.Currency, o.Status.ToString()), $"/app/merchandising/orders/{o.Id}")).ToList(), page, size, total);
        }
        if (kind != "milestones") return null;
        var (from, to) = (c.From, c.To);
        var m = from x in db.MerchMilestones.AsNoTracking()
                join o in Orders(db, c) on x.OrderId equals o.Id
                where x.DueDate >= @from && x.DueDate <= to
                select new { x.Id, x.OrderId, x.DueDate, x.Name, x.Status, x.CompletedOn, o.Buyer, o.BuyerOrderNumber };
        var count = await m.CountAsync(c.Ct);
        var items = await m.OrderByDescending(x => x.DueDate).ThenBy(x => x.Id).Skip((page - 1) * size).Take(size).ToListAsync(c.Ct);
        return new ModuleRecordsDto(kind, "Milestones", new[] { "Due", "Milestone", "Buyer", "Order", "Status", "Completed" },
            items.Select(x => new ModuleRecord(Cells(x.DueDate, x.Name, x.Buyer, x.BuyerOrderNumber, x.Status.ToString(), x.CompletedOn), $"/app/merchandising/orders/{x.OrderId}")).ToList(), page, size, count);
    }
}

/// <summary>Purchase orders, deliveries and stock.</summary>
internal sealed class SupplyModule : IAnalyticsModule
{
    public ModuleDefinition Definition { get; } = new("supply", "Procurement & inventory", "Commercial",
        "What is bought from whom, whether suppliers deliver on time and in quality, and which items run low.",
        new[] { Permissions.InventoryView, Permissions.DocCatProcurement }, Array.Empty<string>(),
        new[] { new ModuleRecordKind("purchase-orders", "Supplier purchase orders", Permissions.DocCatProcurement), new ModuleRecordKind("movements", "Stock movements", Permissions.InventoryView) }, "/app/inventory");

    private static IQueryable<T> InFactories<T>(IQueryable<T> q, ModuleContext c) where T : class
    {
        if (c.FactoryId is { } f) q = q.Where(x => EF.Property<Guid>(x, "FactoryId") == f);
        if (c.Caller.IsPlatform) return q;
        var ids = c.Caller.FactoryIds.ToList();
        return q.Where(x => ids.Contains(EF.Property<Guid>(x, "FactoryId")));
    }

    private static string Key(string? s) => (s ?? "").Trim().ToUpperInvariant();

    public async Task<ModuleResult> BuildAsync(ModuleContext c)
    {
        var ct = c.Ct;
        var stock = c.Caller.Has(Permissions.InventoryView);
        var r = c.Round();
        var docsT = r.Run(db => c.DocsAsync(db, "procurement.supplier_po", "store.grn"));
        var itemsT = r.Run(async db => !stock ? new() : await InFactories(db.InventoryItems.AsNoTracking(), c).Where(i => i.IsActive).OrderBy(i => i.Code).Select(i => new
        {
            i.Code, i.Name, i.Category, i.Unit, i.ReorderLevel,
            In = db.StockMovements.Where(m => m.ItemId == i.Id && m.Kind == "RECEIPT").Sum(m => (decimal?)m.Quantity) ?? 0,
            Out = db.StockMovements.Where(m => m.ItemId == i.Id && m.Kind == "ISSUE").Sum(m => (decimal?)m.Quantity) ?? 0,
        }).Take(RowCap).ToListAsync(ct));
        var movesT = r.Run(async db => !stock ? new() : await InFactories(db.StockMovements.AsNoTracking(), c).GroupBy(m => new { m.MovementDate, m.Kind }).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct));
        var requisitionsT = r.Run(async db =>
        {
            if (c.Headline || !c.HasDocs(Permissions.DocCatStore)) return new();
            var (a, b, _, _) = c.Bounds();
            var q = BunonBrain.Infrastructure.Documents.DocScope.Visible(db, c.Caller).Where(d => d.TypeCode == "store.requisition" && d.CreatedAt >= a && d.CreatedAt < b);
            if (c.FactoryId is { } f) q = q.Where(d => d.FactoryId == f);
            return await q.Select(d => new { d.SubmittedAt, d.DecidedAt }).ToListAsync(ct);
        });
        await Task.WhenAll(docsT, itemsT, movesT, requisitionsT);

        var docs = docsT.Result;
        var pos = docs.Where(d => d.TypeCode == "procurement.supplier_po" && d.Approved).Select(d => (Doc: d, Date: DocJson.Date(d.Data["poDate"]), Due: DocJson.Date(d.Data["deliveryDate"]), Supplier: DocJson.Str(d.Data["supplier"]) ?? "Not recorded",
            Number: DocJson.Str(d.Data["poNumber"]), Currency: (DocJson.Str(d.Data["currency"]) ?? "?").ToUpperInvariant(), Value: (double)(DocJson.Dec(d.Data["totalValue"]) ?? 0))).ToList();
        var grns = docs.Where(d => d.TypeCode == "store.grn" && d.Approved).Select(d =>
        {
            var lines = DocJson.Rows(d.Data, "items").OfType<System.Text.Json.Nodes.JsonObject>().ToList();
            return (Doc: d, On: DocJson.Date(d.Data["receivedOn"]), Supplier: DocJson.Str(d.Data["supplier"]) ?? "Not recorded", Po: DocJson.Str(d.Data["poReference"]),
                Received: (double)lines.Sum(x => DocJson.Dec(x["receivedQty"]) ?? 0), Rejected: (double)lines.Sum(x => DocJson.Dec(x["rejectedQty"]) ?? 0));
        }).ToList();
        var poNow = pos.Where(p => c.InPeriod(p.Date)).ToList();
        var poOld = pos.Where(p => c.InPrev(p.Date)).ToList();
        var grnNow = grns.Where(g => c.InPeriod(g.On)).ToList();
        var grnOld = grns.Where(g => c.InPrev(g.On)).ToList();
        // The first receipt that names the purchase order (same factory).
        var deliveries = pos.Where(p => p.Number is not null).Select(p => (p, First: grns.Where(g => g.Doc.FactoryId == p.Doc.FactoryId && g.On is not null && Key(g.Po) == Key(p.Number)).Select(g => g.On).Min())).ToList();
        var delivered = deliveries.Where(x => c.InPeriod(x.First) && x.p.Due is not null).ToList();
        var deliveredOld = deliveries.Where(x => c.InPrev(x.First) && x.p.Due is not null).ToList();
        var outstanding = deliveries.Where(x => x.First is null && x.p.Due is { } d && d < c.Today).ToList();
        var items = c.Capped(itemsT.Result, "items");
        var low = items.Where(i => i.ReorderLevel is { } l && i.In - i.Out <= l).ToList();

        var seesPo = c.HasDocs(Permissions.DocCatProcurement);
        var kpis = new List<ModuleKpi>();
        if (seesPo)
        {
            kpis.Add(ModuleKpi.Of("supply.orders", "Purchase orders", pos.Count == 0 ? null : poNow.Count, "orders", "Approved supplier purchase orders dated in the period.", c.Before(poOld.Count, poOld.Count > 0), note: Waiting(docs.Where(d => d.TypeCode == "procurement.supplier_po"), "purchase orders")));
            foreach (var g in poNow.GroupBy(p => p.Currency).OrderByDescending(g => g.Sum(x => x.Value)).Take(2))
                kpis.Add(ModuleKpi.Of($"supply.value.{g.Key}", $"Ordered value ({g.Key})", g.Sum(x => x.Value), g.Key, "Total value of the period's approved purchase orders in this currency. Currencies are never added together.",
                    c.Before(poOld.Where(p => p.Currency == g.Key).Sum(p => p.Value), poOld.Any(p => p.Currency == g.Key))));
        }
        if (seesPo && c.HasDocs(Permissions.DocCatStore))
        {
            kpis.Add(ModuleKpi.Ratio("supply.on_time", "Delivered on time", delivered.Count(x => x.First <= x.p.Due), delivered.Count, "Purchase orders whose first goods receipt came by the delivery date ÷ purchase orders first received in the period × 100.",
                deliveredOld.Count(x => x.First <= x.p.Due), deliveredOld.Count, ModuleKpi.Up, delivered.Count is > 0 and < 5 ? $"Only {delivered.Count} deliveries could be matched to a purchase order." : null));
            var lead = delivered.Where(x => x.p.Date is not null).Select(x => (double)(x.First!.Value.DayNumber - x.p.Date!.Value.DayNumber)).ToList();
            kpis.Add(ModuleKpi.Of("supply.lead", "Lead time", ModuleMath.Median(lead), "days", "Median days from the purchase order date to its first goods receipt.", better: ModuleKpi.Down, kind: MetricKinds.Derived));
        }
        if (c.HasDocs(Permissions.DocCatStore))
            kpis.Add(ModuleKpi.Ratio("supply.rejected", "Rejected at receipt", grnNow.Sum(g => g.Rejected), grnNow.Sum(g => g.Received), "Rejected ÷ received quantity on the period's approved goods receipts × 100.",
                grnOld.Sum(g => g.Rejected), grnOld.Sum(g => g.Received), ModuleKpi.Down, Waiting(docs.Where(d => d.TypeCode == "store.grn"), "goods receipts")));
        if (stock)
            kpis.Add(ModuleKpi.Of("supply.low", "Items at or below reorder level", items.Count == 0 ? null : low.Count, "items", "Active items whose balance (receipts − issues) is at or below their reorder level, now.", better: ModuleKpi.Down,
                note: items.Count == 0 ? null : $"of {items.Count(i => i.ReorderLevel is not null)} items with a reorder level"));

        var moves = movesT.Result;
        var trend = stock
            ? c.Breakdown("supply-movements", "Stock movements", "movements", "Posted receipts and issues by movement date. Counted, not added up: items use different units.", moves.Select(m => (m.Key.MovementDate, m.Key.Kind, (double)m.N)), Words)
            : c.Count("supply-orders", "Purchase orders over time", "orders", "Approved purchase orders by their date.", "Purchase orders", poNow.Concat(poOld).Select(p => p.Date!.Value));
        if (c.Headline) return new ModuleResult(kpis, new[] { trend });

        var charts = new List<ModuleChart> { trend };
        foreach (var g in poNow.GroupBy(p => p.Currency).OrderByDescending(g => g.Sum(x => x.Value)).Take(2))
            charts.Add(Bars($"supply-suppliers-{g.Key.ToLowerInvariant()}", $"Ordered from whom ({g.Key})", g.Key, "Value of the period's approved purchase orders per supplier, in this currency.", g.GroupBy(p => Key(p.Supplier)).Select(x => (x.Key, x.First().Supplier, x.Sum(p => p.Value)))));
        var categories = poNow.SelectMany(p => DocJson.Rows(p.Doc.Data, "items").OfType<System.Text.Json.Nodes.JsonObject>().Select(i => (p.Currency, Category: DocJson.Str(i["category"]) ?? "", Amount: (double)(DocJson.Dec(i["amount"]) ?? 0)))).ToList();
        if (categories.GroupBy(x => x.Currency).OrderByDescending(g => g.Sum(x => x.Amount)).FirstOrDefault() is { } main)
            charts.Add(Donut("supply-categories", $"What is bought ({main.Key})", main.Key, "Value of the purchase order lines per material category, in the main currency.", main.GroupBy(x => x.Category).Select(x => (x.Key, Words(x.Key), x.Sum(y => y.Amount)))));
        if (grnNow.Count > 0)
            charts.Add(Bars("supply-quality", "Rejected share by supplier", "%", "Rejected ÷ received quantity per supplier on the period's approved goods receipts × 100.",
                grnNow.GroupBy(g => Key(g.Supplier)).Where(g => g.Sum(x => x.Received) > 0).Select(g => (g.Key, g.First().Supplier, g.Sum(x => x.Rejected) / g.Sum(x => x.Received) * 100))));
        if (stock)
        {
            charts.Add(Progress("supply-low", "Closest to running out", "of reorder level", "Balance against the reorder level per item, each in its own unit; lowest share first.",
                low.Where(i => i.ReorderLevel > 0).OrderBy(i => (i.In - i.Out) / i.ReorderLevel!.Value).ThenBy(i => i.Code).Select(i => (i.Code, $"{i.Name} ({i.Unit})", (double)Math.Max(0, i.In - i.Out), (double)i.ReorderLevel!.Value))));
            charts.Add(Donut("supply-items", "Catalogue by category", "items", "Active inventory items per category.", Tally(items.Select(i => i.Category))));
        }

        var tables = new List<ModuleTable>();
        if (seesPo && pos.Count > 0)
            tables.Add(new("suppliers", "Supplier performance", new[] { "Supplier", "Purchase orders", "Received", "On time %", "Median lead days", "Rejected %", "Past due, nothing received" },
                pos.GroupBy(p => Key(p.Supplier)).Select(g =>
                {
                    var mine = deliveries.Where(x => Key(x.p.Supplier) == g.Key).ToList();
                    var got = mine.Where(x => x.First is not null && x.p.Due is not null).ToList();
                    var receipts = grns.Where(x => Key(x.Supplier) == g.Key).ToList();
                    return Cells(g.First().Supplier, g.Count(), got.Count, AnalyticsMath.Pct(got.Count(x => x.First <= x.p.Due), got.Count), ModuleMath.Median(got.Where(x => x.p.Date is not null).Select(x => (double)(x.First!.Value.DayNumber - x.p.Date!.Value.DayNumber))),
                        AnalyticsMath.Pct(receipts.Sum(x => x.Rejected), receipts.Sum(x => x.Received)), outstanding.Count(x => Key(x.p.Supplier) == g.Key));
                }).ToList(), "Over all approved purchase orders on record, not only the period."));
        if (stock && low.Count > 0)
            tables.Add(new("low", "Items at or below reorder level", new[] { "Item", "Name", "Category", "Balance", "Reorder level", "Unit" }, low.OrderBy(i => i.Code).Take(100).Select(i => Cells(i.Code, i.Name, Words(i.Category), i.In - i.Out, i.ReorderLevel, i.Unit)).ToList()));
        var limits = new List<string> { "Purchase orders and receipts count once approved; drafts and waiting ones don't." };
        if (stock && !moves.Any(m => m.Key.Kind == "ISSUE"))
            limits.Add("No stock issue has been posted yet, so consumption, stock turnover, days of cover and a consumption forecast can't be calculated.");
        if (requisitionsT.Result.Count > 0)
            kpis.Add(Duration("supply.requisition", "Requisition decision time", "Median time from submitting a store requisition to its decision, for requisitions created in the period.",
                requisitionsT.Result.Where(x => x is { SubmittedAt: not null, DecidedAt: not null }).Select(x => x.DecidedAt!.Value - x.SubmittedAt!.Value), note: $"{requisitionsT.Result.Count} requisitions, {requisitionsT.Result.Count(x => x.DecidedAt is null)} undecided"));
        return new ModuleResult(kpis, charts, tables, null, limits);
    }

    public async Task<ModuleRecordsDto?> RecordsAsync(ModuleContext c, string kind, int page, int size)
    {
        if (kind == "purchase-orders" && c.HasDocs(Permissions.DocCatProcurement))
        {
            var docs = (await c.DocsAsync(c.Db, "procurement.supplier_po")).Where(d => c.InPeriod(DocJson.Date(d.Data["poDate"]))).OrderByDescending(d => DocJson.Date(d.Data["poDate"])).ToList();
            return Page(kind, "Supplier purchase orders", new[] { "PO number", "Date", "Supplier", "Value", "Currency", "Delivery", "Status" },
                docs.Select(d => new ModuleRecord(Cells(DocJson.Str(d.Data["poNumber"]), DocJson.Date(d.Data["poDate"]), DocJson.Str(d.Data["supplier"]), DocJson.Dec(d.Data["totalValue"]), DocJson.Str(d.Data["currency"]), DocJson.Date(d.Data["deliveryDate"]), Words(d.Status)),
                    $"/app/documents/{d.Id}")).ToList(), page, size);
        }
        if (kind != "movements" || !c.Caller.Has(Permissions.InventoryView)) return null;
        var (from, to) = (c.From, c.To);
        var q = InFactories(c.Db.StockMovements.AsNoTracking(), c).Where(m => m.MovementDate >= from && m.MovementDate <= to);
        var total = await q.CountAsync(c.Ct);
        var rows = await q.OrderByDescending(m => m.MovementDate).ThenByDescending(m => m.Id).Skip((page - 1) * size).Take(size)
            .Select(m => new { m.MovementDate, m.Kind, m.Quantity, m.DocumentId, m.DocumentReference, m.Counterparty, Item = c.Db.InventoryItems.Where(i => i.Id == m.ItemId).Select(i => new { i.Code, i.Name, i.Unit }).FirstOrDefault() }).ToListAsync(c.Ct);
        return new ModuleRecordsDto(kind, "Stock movements", new[] { "Date", "Kind", "Item", "Name", "Quantity", "Unit", "Document", "Counterparty" },
            rows.Select(m => new ModuleRecord(Cells(m.MovementDate, Words(m.Kind), m.Item?.Code, m.Item?.Name, m.Quantity, m.Item?.Unit, m.DocumentReference, m.Counterparty), "/app/inventory")).ToList(), page, size, total);
    }
}

/// <summary>Supplier bills, payments, letters of credit and export invoices, always per currency.</summary>
internal sealed class FinanceModule : IAnalyticsModule
{
    public ModuleDefinition Definition { get; } = new("finance", "Finance & commercial", "Commercial",
        "What is owed and when it falls due, what was paid, and which letters of credit are close to their dates.",
        new[] { Permissions.DocCatAccounts, Permissions.DocCatCommercial }, Array.Empty<string>(),
        new[] { new ModuleRecordKind("bills", "Supplier bills", Permissions.DocCatAccounts), new ModuleRecordKind("lcs", "Export letters of credit", Permissions.DocCatCommercial), new ModuleRecordKind("invoices", "Commercial invoices", Permissions.DocCatCommercial) }, "/app/documents");

    private static string Currency(Doc d) => (DocJson.Str(d.Data["currency"]) ?? "?").ToUpperInvariant();
    private static double Amount(Doc d, string field) => (double)(DocJson.Dec(d.Data[field]) ?? 0);
    private static string Key(string? s) => (s ?? "").Trim().ToUpperInvariant();

    public async Task<ModuleResult> BuildAsync(ModuleContext c)
    {
        var docs = await c.Round().Run(db => c.DocsAsync(db, "accounts.supplier_bill", "accounts.payment_voucher", "commercial.export_lc", "commercial.invoice"));
        var bills = docs.Where(d => d.TypeCode == "accounts.supplier_bill").ToList();
        var vouchers = docs.Where(d => d.TypeCode == "accounts.payment_voucher" && d.Approved).ToList();
        var lcs = docs.Where(d => d.TypeCode == "commercial.export_lc" && d.Approved).ToList();
        var invoices = docs.Where(d => d.TypeCode == "commercial.invoice" && d.Live).ToList();
        var (accounts, commercial) = (c.HasDocs(Permissions.DocCatAccounts), c.HasDocs(Permissions.DocCatCommercial));

        // A bill is reduced by the approved vouchers that name it, in the same currency and factory.
        var owed = bills.Where(b => b.Approved).Select(b =>
        {
            var no = Key(DocJson.Str(b.Data["billNo"]));
            var paid = no == "" ? 0 : vouchers.Where(v => v.FactoryId == b.FactoryId && Currency(v) == Currency(b) && Key(DocJson.Str(v.Data["billReference"])) == no).Sum(v => Amount(v, "amount"));
            var due = DocJson.Date(b.Data["dueDate"]);
            return (Bill: b, Supplier: DocJson.Str(b.Data["supplier"]) ?? "Not recorded", Date: DocJson.Date(b.Data["billDate"]), Due: due, Currency: Currency(b), Total: Amount(b, "totalValue"), Open: Math.Max(0, Amount(b, "totalValue") - paid));
        }).ToList();
        var openBills = owed.Where(b => b.Open > 0).ToList();
        double Days(DateOnly d) => d.DayNumber - c.Today.DayNumber;

        var kpis = new List<ModuleKpi>();
        if (accounts)
        {
            foreach (var g in owed.GroupBy(b => b.Currency).OrderByDescending(g => g.Sum(x => x.Open)).Take(2))
            {
                kpis.Add(ModuleKpi.Of($"finance.payable.{g.Key}", $"Payable ({g.Key})", g.Sum(x => x.Open), g.Key, "Approved supplier bills minus the approved payment vouchers that name them, in this currency, now.", better: ModuleKpi.Down, note: Waiting(bills, "bills")));
                kpis.Add(ModuleKpi.Of($"finance.overdue.{g.Key}", $"Overdue ({g.Key})", g.Where(x => x.Due < c.Today).Sum(x => x.Open), g.Key, "The unpaid part of approved bills whose due date has passed, now.", better: ModuleKpi.Down));
                kpis.Add(ModuleKpi.Of($"finance.billed.{g.Key}", $"Billed in the period ({g.Key})", g.Where(x => c.InPeriod(x.Date)).Sum(x => x.Total), g.Key, "Approved supplier bills dated in the period.",
                    c.Before(g.Where(x => c.InPrev(x.Date)).Sum(x => x.Total), g.Any(x => c.InPrev(x.Date)))));
            }
            foreach (var g in vouchers.Where(v => c.InPeriod(DocJson.Date(v.Data["voucherDate"]))).GroupBy(Currency).OrderByDescending(g => g.Count()).Take(2))
                kpis.Add(ModuleKpi.Of($"finance.paid.{g.Key}", $"Paid ({g.Key})", g.Sum(v => Amount(v, "amount")), g.Key, "Approved payment vouchers dated in the period, in this currency."));
            if (owed.Count == 0)
                kpis.Add(ModuleKpi.Of("finance.payable", "Payable", null, "", "Approved supplier bills minus the approved payment vouchers that name them.", note: Waiting(bills, "bills") ?? "No supplier bill on record."));
        }
        if (commercial)
        {
            var expiring = lcs.Count(l => DocJson.Date(l.Data["expiryDate"]) is { } e && Days(e) is >= 0 and <= 60);
            foreach (var g in lcs.Where(l => DocJson.Date(l.Data["expiryDate"]) is not { } e || e >= c.Today).GroupBy(Currency).Take(2))
                kpis.Add(ModuleKpi.Of($"finance.lc.{g.Key}", $"Open LC value ({g.Key})", g.Sum(l => Amount(l, "lcValue")), g.Key, "Value of approved export letters of credit that haven't expired, now.", note: $"{g.Count()} LCs"));
            kpis.Add(ModuleKpi.Of("finance.lc_expiring", "LCs expiring in 60 days", lcs.Count == 0 ? null : expiring, "LCs", "Approved export letters of credit whose expiry date is within the next 60 days.", better: ModuleKpi.Down, note: Waiting(docs.Where(d => d.TypeCode == "commercial.export_lc"), "LCs")));
        }

        var main = owed.GroupBy(b => b.Currency).OrderByDescending(g => g.Sum(x => x.Total)).FirstOrDefault()?.Key;
        ModuleChart trend;
        if (accounts && main is not null)
            trend = c.Trend("finance-billed", $"Supplier bills over time ({main})", main, "Approved supplier bills by bill date, in the currency with the largest total.", "Billed",
                owed.Where(b => b.Currency == main && b.Date is not null).GroupBy(b => b.Date!.Value).ToDictionary(g => g.Key, g => g.Sum(x => x.Total)), type: ChartTypes.Column);
        else
        {
            var cur = invoices.GroupBy(Currency).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key ?? "";
            trend = c.Trend("finance-invoiced", $"Export invoices over time{(cur == "" ? "" : $" ({cur})")}", cur, "Commercial invoices by invoice date (rejected ones left out).", "Invoiced",
                invoices.Where(i => Currency(i) == cur && DocJson.Date(i.Data["invoiceDate"]) is not null).GroupBy(i => DocJson.Date(i.Data["invoiceDate"])!.Value).ToDictionary(g => g.Key, g => g.Sum(i => Amount(i, "totalAmount"))), type: ChartTypes.Column);
        }
        if (c.Headline) return new ModuleResult(kpis, new[] { trend });

        var charts = new List<ModuleChart> { trend };
        foreach (var g in openBills.GroupBy(b => b.Currency).OrderByDescending(g => g.Sum(x => x.Open)).Take(2))
        {
            var bands = new (string Label, Func<double, bool> In)[] { ("Overdue over 30 days", d => d < -30), ("Overdue 1–30 days", d => d is < 0 and >= -30), ("Due in 0–30 days", d => d is >= 0 and <= 30), ("Due in 31–60 days", d => d is > 30 and <= 60), ("Later", d => d > 60) };
            var cur = g.Key.ToLowerInvariant();
            charts.Add(Bars($"finance-ageing-{cur}", $"When bills fall due ({g.Key})", g.Key, "Unpaid part of approved bills by days to their due date, in this currency.", bands.Select(x => (x.Label, x.Label, g.Where(y => y.Due is { } d && x.In(Days(d))).Sum(y => y.Open))), type: ChartTypes.Column, sort: false,
                note: g.Any(y => y.Due is null) ? $"{g.Count(y => y.Due is null)} bills have no due date." : null));
            charts.Add(Bars($"finance-suppliers-{cur}", $"Owed to whom ({g.Key})", g.Key, "Unpaid part of approved bills per supplier.", g.GroupBy(x => Key(x.Supplier)).Select(x => (x.Key, x.First().Supplier, x.Sum(y => y.Open)))));
        }
        if (commercial)
        {
            foreach (var g in lcs.GroupBy(Currency).Take(1))
                charts.Add(Donut("finance-lc-buyers", $"LC value by buyer ({g.Key})", g.Key, "Value of approved export LCs per buyer, in this currency.", g.GroupBy(l => DocJson.Str(l.Data["buyer"]) ?? "Not recorded").Select(x => (x.Key, x.Key, x.Sum(l => Amount(l, "lcValue"))))));
            charts.Add(Donut("finance-invoice-status", "Export invoices by approval", "invoices", "Commercial invoices dated in the period by document status.", Tally(invoices.Where(i => c.InPeriod(DocJson.Date(i.Data["invoiceDate"]))).Select(i => i.Status))));
        }
        var tables = new List<ModuleTable>();
        if (openBills.Count > 0)
            tables.Add(new("bills", "Unpaid bills", new[] { "Bill", "Supplier", "Due", "Days to due", "Total", "Unpaid", "Currency" },
                openBills.OrderBy(b => b.Due ?? DateOnly.MaxValue).Take(100).Select(b => Cells(DocJson.Str(b.Bill.Data["billNo"]), b.Supplier, b.Due, b.Due is { } d ? Days(d) : null, b.Total, b.Open, b.Currency)).ToList()));
        if (lcs.Count > 0)
            tables.Add(new("lcs", "Letters of credit", new[] { "LC number", "Buyer", "Value", "Currency", "Latest shipment", "Expiry", "Days left" },
                lcs.OrderBy(l => DocJson.Date(l.Data["expiryDate"])).Take(100).Select(l => Cells(DocJson.Str(l.Data["lcNumber"]), DocJson.Str(l.Data["buyer"]), DocJson.Dec(l.Data["lcValue"]), Currency(l), DocJson.Date(l.Data["latestShipmentDate"]), DocJson.Date(l.Data["expiryDate"]),
                    DocJson.Date(l.Data["expiryDate"]) is { } e ? Days(e) : null)).ToList()));
        return new ModuleResult(kpis, charts, tables, null, new[]
        {
            "Amounts in different currencies are never added together, because no exchange rate is recorded.",
            "A payment reduces a bill only when its voucher names the bill number.",
            "Profit, cash flow and budget against actual can't be calculated: sales receipts, wages and budgets aren't recorded.",
        });
    }

    public async Task<ModuleRecordsDto?> RecordsAsync(ModuleContext c, string kind, int page, int size)
    {
        async Task<ModuleRecordsDto> List(string type, string title, string date, string[] columns, Func<Doc, IReadOnlyList<object?>> cells)
        {
            var docs = (await c.DocsAsync(c.Db, type)).Where(d => c.InPeriod(DocJson.Date(d.Data[date]))).OrderByDescending(d => DocJson.Date(d.Data[date])).ToList();
            return Page(kind, title, columns, docs.Select(d => new ModuleRecord(cells(d), $"/app/documents/{d.Id}")).ToList(), page, size);
        }
        return kind switch
        {
            "bills" when c.HasDocs(Permissions.DocCatAccounts) => await List("accounts.supplier_bill", "Supplier bills", "billDate", new[] { "Bill", "Date", "Supplier", "Total", "Currency", "Due", "Status" },
                d => Cells(DocJson.Str(d.Data["billNo"]), DocJson.Date(d.Data["billDate"]), DocJson.Str(d.Data["supplier"]), DocJson.Dec(d.Data["totalValue"]), Currency(d), DocJson.Date(d.Data["dueDate"]), Words(d.Status))),
            "lcs" when c.HasDocs(Permissions.DocCatCommercial) => await List("commercial.export_lc", "Export letters of credit", "issueDate", new[] { "LC number", "Issued", "Buyer", "Value", "Currency", "Expiry", "Status" },
                d => Cells(DocJson.Str(d.Data["lcNumber"]), DocJson.Date(d.Data["issueDate"]), DocJson.Str(d.Data["buyer"]), DocJson.Dec(d.Data["lcValue"]), Currency(d), DocJson.Date(d.Data["expiryDate"]), Words(d.Status))),
            "invoices" when c.HasDocs(Permissions.DocCatCommercial) => await List("commercial.invoice", "Commercial invoices", "invoiceDate", new[] { "Invoice", "Date", "Buyer", "Total", "Currency", "LC", "Status" },
                d => Cells(DocJson.Str(d.Data["invoiceNo"]), DocJson.Date(d.Data["invoiceDate"]), DocJson.Str(d.Data["buyer"]), DocJson.Dec(d.Data["totalAmount"]), Currency(d), DocJson.Str(d.Data["lcNumber"]), Words(d.Status))),
            _ => null,
        };
    }
}
