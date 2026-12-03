using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using R = BunonBrain.Application.Access.SystemRoles;

namespace BunonBrain.Api.Tests;

/// <summary>
/// The document engine end to end on PostgreSQL: store documents moving stock only when
/// approved (never below zero), separation of duties, review-then-approve for high-risk
/// documents, category / factory / line isolation, duplicate prevention, generation from
/// production records, append-only history and notifications to the responsible people.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class DbDocumentTests
{
    private readonly PostgresStack _stack;
    public DbDocumentTests(PostgresStack stack) { _stack = stack; }
    private DbApiFactory Api => _stack.Local;

    private sealed record Reply(HttpStatusCode Status, JsonElement Body, string Raw)
    {
        public string? Code => Body.ValueKind == JsonValueKind.Object && Body.TryGetProperty("code", out var c) ? c.GetString() : null;
    }

    private async Task<Reply> Send(HttpMethod method, string path, string bearer, object? body = null)
    {
        using var client = Api.RawClient();
        using var req = new HttpRequestMessage(method, path) { Content = body is null ? null : Rag.Json(body) };
        req.Headers.Add(TestClientIpStartupFilter.Header, TestClientIpStartupFilter.NewAddress());
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        var res = await client.SendAsync(req);
        var raw = Encoding.UTF8.GetString(await res.Content.ReadAsByteArrayAsync());
        var json = raw.TrimStart().StartsWith('{') || raw.TrimStart().StartsWith('[') ? JsonDocument.Parse(raw).RootElement.Clone() : default;
        return new Reply(res.StatusCode, json, raw);
    }

    private static void Is(HttpStatusCode expected, Reply r, string? code = null)
    {
        Assert.True(r.Status == expected, $"expected {(int)expected}, got {(int)r.Status}: {r.Raw}");
        if (code is not null) Assert.Equal(code, r.Code);
    }

    private sealed record Person(Guid Id, string Token);

    private async Task<Person> NewPerson(string role, Guid factory, string? line = null)
    {
        using var scope = Api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BunonBrainDbContext>();
        var id = Guid.NewGuid();
        var user = new User { Id = id, Email = $"{role.ToLowerInvariant()}-{id:N}@documents.test", PasswordHash = "not-a-real-hash" };
        user.Roles.Add(new UserRole { UserId = id, RoleId = role });
        user.Factories.Add(new UserFactoryAssignment { UserId = id, FactoryId = factory });
        if (line is not null) user.Lines.Add(new UserProductionLineAssignment { UserId = id, LineId = line });
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var snapshot = await scope.ServiceProvider.GetRequiredService<IAccessSnapshotLoader>().LoadAsync(id, default);
        return new Person(id, scope.ServiceProvider.GetRequiredService<ITokenService>().IssueAccessToken(snapshot!, out _));
    }

    private async Task<(Guid Factory, string Line)> NewFactory()
    {
        var t = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var factory = Guid.NewGuid();
        var line = $"dl-{t.ToLowerInvariant()}";
        await Db(async db =>
        {
            db.Factories.Add(new Factory { Id = factory, Code = $"D{t}", Name = $"Docs {t}" });
            await db.SaveChangesAsync();
            db.ProductionLines.Add(new ProductionLine { Id = line, Name = $"Line {t}", Workstations = 10, FactoryId = factory });
            await db.SaveChangesAsync();
        });
        return (factory, line);
    }

    private Task Db(Func<BunonBrainDbContext, Task> work) => Rag.WithDb(Api, async db => { await work(db); return 0; });

    private static string Id(Reply r) => r.Body.GetProperty("document").GetProperty("id").GetString()!;
    private static string Status(Reply r) => r.Body.GetProperty("document").GetProperty("status").GetString()!;
    private static string Today => DateTime.UtcNow.AddHours(6).ToString("yyyy-MM-dd");

    private static object Grn(string challan, decimal accepted) => new
    {
        supplier = "ABC Textiles", challanNo = challan, receivedOn = Today,
        items = new[] { new { itemCode = "FAB-01", itemName = "Single jersey", category = "FABRIC", unit = "kg", receivedQty = accepted, acceptedQty = accepted, rejectedQty = 0, unitCost = 3.5 } },
    };

    [DockerFact]
    public async Task Approved_store_documents_move_stock_and_stock_never_goes_below_zero()
    {
        var (f, _) = await NewFactory();
        var store = await NewPerson(R.StoreOfficer, f);
        var manager = await NewPerson(R.FactoryManager, f);
        var challan = $"CH-{Guid.NewGuid():N}"[..14];

        var grn = await Send(HttpMethod.Post, "/api/documents", store.Token, new { factoryId = f, typeCode = "store.grn", mode = "form", data = Grn(challan, 100) });
        Is(HttpStatusCode.Created, grn);
        var grnId = Id(grn);
        Assert.Equal(350m, grn.Body.GetProperty("data").GetProperty("totalAmount").GetDecimal());
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{grnId}/submit", store.Token, new { }));
        Is(HttpStatusCode.Forbidden, await Send(HttpMethod.Post, $"/api/documents/{grnId}/approve", store.Token, new { }));   // no approve permission
        var approved = await Send(HttpMethod.Post, $"/api/documents/{grnId}/approve", manager.Token, new { note = "Checked against challan" });
        Is(HttpStatusCode.OK, approved);
        Assert.True(approved.Body.GetProperty("stockPosted").GetBoolean());

        var items = await Send(HttpMethod.Get, $"/api/inventory/items?factoryId={f}", store.Token);
        Assert.Equal(100m, items.Body[0].GetProperty("balance").GetDecimal());

        // A second GRN with the same challan and supplier is a duplicate.
        Is(HttpStatusCode.Conflict, await Send(HttpMethod.Post, "/api/documents", store.Token, new { factoryId = f, typeCode = "store.grn", mode = "form", data = Grn(challan, 5) }), "duplicate_document");

        // Issuing more than the balance can't be submitted.
        var tooMuch = await Send(HttpMethod.Post, "/api/documents", store.Token, new
        {
            factoryId = f, typeCode = "store.issue", mode = "form",
            data = new { issuedTo = "Cutting", issuedOn = Today, items = new[] { new { itemCode = "fab-01", quantity = 150 } } },
        });
        Is(HttpStatusCode.Created, tooMuch);
        Assert.Contains(tooMuch.Body.GetProperty("checks").GetProperty("errors").EnumerateArray(), e => e.GetProperty("code").GetString() == "insufficient_stock");
        Is(HttpStatusCode.BadRequest, await Send(HttpMethod.Post, $"/api/documents/{Id(tooMuch)}/submit", store.Token, new { }), "not_ready");

        var issue = await Send(HttpMethod.Put, $"/api/documents/{Id(tooMuch)}", store.Token, new
        {
            data = new { issuedTo = "Cutting", issuedOn = Today, items = new[] { new { itemCode = "FAB-01", quantity = 40 } } }, changeNote = "Reduced to what is in stock",
        });
        Is(HttpStatusCode.OK, issue);
        Assert.Equal(2, issue.Body.GetProperty("document").GetProperty("currentVersion").GetInt32());
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(issue)}/submit", store.Token, new { }));
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(issue)}/approve", manager.Token, new { }));
        items = await Send(HttpMethod.Get, $"/api/inventory/items?factoryId={f}", store.Token);
        Assert.Equal(60m, items.Body[0].GetProperty("balance").GetDecimal());

        // Posted documents can't be revised, and the ledger and versions are append-only.
        Is(HttpStatusCode.Conflict, await Send(HttpMethod.Post, $"/api/documents/{grnId}/revise", store.Token, new { note = "fix" }), "stock_posted");
        await Db(async db =>
        {
            await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync("UPDATE stock_movements SET \"Quantity\" = 1"));
            await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync($"DELETE FROM factory_document_versions WHERE \"DocumentId\" = '{grnId}'"));
        });
    }

    private static string[] Warnings(Reply r) =>
        r.Body.GetProperty("checks").GetProperty("warnings").EnumerateArray().Select(w => w.GetProperty("code").GetString()!).ToArray();

    [DockerFact]
    public async Task Procurement_documents_are_calculated_checked_against_each_other_and_approved_by_management()
    {
        var (f, _) = await NewFactory();
        var buyer = await NewPerson(R.ProcurementOfficer, f);
        var store = await NewPerson(R.StoreOfficer, f);
        var manager = await NewPerson(R.FactoryManager, f);
        var poNo = $"SPO-{Guid.NewGuid():N}"[..14];

        // A supplier PO: amounts and totals are the server's.
        var po = await Send(HttpMethod.Post, "/api/documents", buyer.Token, new
        {
            factoryId = f, typeCode = "procurement.supplier_po", mode = "form",
            data = new
            {
                supplier = "ABC Textiles", poNumber = poNo, poDate = Today, currency = "USD", deliveryDate = Today,
                items = new[]
                {
                    new { itemCode = "FAB-01", description = "Single jersey", unit = "kg", quantity = 100, unitPrice = 3.5, amount = 1 },
                    new { itemCode = "FAB-02", description = "Rib", unit = "kg", quantity = 50, unitPrice = 4.0, amount = 0 },
                },
            },
        });
        Is(HttpStatusCode.Created, po);
        var data = po.Body.GetProperty("data");
        Assert.Equal(350m, data.GetProperty("items")[0].GetProperty("amount").GetDecimal());
        Assert.Equal(550m, data.GetProperty("totalValue").GetDecimal());
        Assert.Equal("HIGH", po.Body.GetProperty("document").GetProperty("risk").GetString());
        var poId = Id(po);

        // The purchase officer prepares; a manager approves (never the preparer).
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{poId}/submit", buyer.Token, new { }));
        Is(HttpStatusCode.Forbidden, await Send(HttpMethod.Post, $"/api/documents/{poId}/approve", buyer.Token, new { }));
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{poId}/approve", manager.Token, new { }));

        // A PI above the PO's value, in another currency, is flagged.
        var pi = await Send(HttpMethod.Post, "/api/documents", buyer.Token, new
        {
            factoryId = f, typeCode = "procurement.pi", mode = "form",
            data = new
            {
                supplier = "ABC Textiles", piNumber = $"PI-{Guid.NewGuid():N}"[..12], piDate = Today, supplierPoNumber = poNo, currency = "EUR",
                lines = new[] { new { description = "Single jersey", quantity = 150, unitPrice = 4 } },
            },
        });
        Is(HttpStatusCode.Created, pi);
        Assert.Contains("over_po_value", Warnings(pi));
        Assert.Contains("currency_mismatch", Warnings(pi));

        // Goods received against the PO beyond what was ordered are flagged on the GRN.
        var grn = await Send(HttpMethod.Post, "/api/documents", store.Token, new
        {
            factoryId = f, typeCode = "store.grn", mode = "form",
            data = new
            {
                supplier = "ABC Textiles", challanNo = $"CH-{Guid.NewGuid():N}"[..12], poReference = poNo, receivedOn = Today,
                items = new[] { new { itemCode = "FAB-01", itemName = "Single jersey", category = "FABRIC", unit = "kg", receivedQty = 120, acceptedQty = 120, rejectedQty = 0 } },
            },
        });
        Is(HttpStatusCode.Created, grn);
        Assert.Contains("over_supplier_po", Warnings(grn));
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(grn)}/submit", store.Token, new { }));
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(grn)}/approve", manager.Token, new { }));

        // The delivery status follows every approved PO line against the approved GRNs.
        var status = await Send(HttpMethod.Post, "/api/documents", buyer.Token, new { factoryId = f, typeCode = "procurement.delivery_status", periodFrom = Today });
        Is(HttpStatusCode.Created, status);
        var lines = status.Body.GetProperty("data").GetProperty("rows").EnumerateArray().Where(x => x.GetProperty("poNumber").GetString() == poNo).ToList();
        var fab1 = lines.Single(x => x.GetProperty("itemCode").GetString() == "FAB-01");
        Assert.Equal("OVER RECEIVED", fab1.GetProperty("status").GetString());
        Assert.Equal(120m, fab1.GetProperty("received").GetDecimal());
        var fab2 = lines.Single(x => x.GetProperty("itemCode").GetString() == "FAB-02");
        Assert.Equal("PENDING", fab2.GetProperty("status").GetString());
        Assert.Equal(50m, fab2.GetProperty("pending").GetDecimal());

        // Bookings flag under-booking; the purchase officer can't prepare another department's documents.
        var booking = await Send(HttpMethod.Post, "/api/documents", buyer.Token, new
        {
            factoryId = f, typeCode = "procurement.booking", mode = "form",
            data = new
            {
                supplier = "XYZ Trims", bookingNo = $"BK-{Guid.NewGuid():N}"[..12], bookedOn = Today, requiredBy = Today,
                items = new[] { new { material = "Main label", unit = "pcs", requiredQty = 1000, bookedQty = 900, unitPrice = 0.02 } },
            },
        });
        Is(HttpStatusCode.Created, booking);
        Assert.Contains("under_booked", Warnings(booking));
        Assert.Equal(18m, booking.Body.GetProperty("data").GetProperty("totalAmount").GetDecimal());
        Assert.True((await Send(HttpMethod.Post, "/api/documents", buyer.Token, new { factoryId = f, typeCode = "store.grn", mode = "form", data = new { } })).Status
            is HttpStatusCode.Forbidden or HttpStatusCode.NotFound);
    }

    private static string[] Codes(Reply r, string kind) =>
        r.Body.GetProperty("checks").GetProperty(kind).EnumerateArray().Select(w => w.GetProperty("code").GetString()!).ToArray();

    [DockerFact]
    public async Task Accounts_bills_are_matched_three_ways_and_vouchers_and_salaries_are_checked()
    {
        var (f, _) = await NewFactory();
        var buyer = await NewPerson(R.ProcurementOfficer, f);
        var store = await NewPerson(R.StoreOfficer, f);
        var accounts = await NewPerson(R.AccountsOfficer, f);
        var manager = await NewPerson(R.FactoryManager, f);
        var poNo = $"SPO-{Guid.NewGuid():N}"[..14];

        // An approved supplier PO for 100 kg, of which 80 kg were accepted on an approved GRN.
        var po = await Send(HttpMethod.Post, "/api/documents", buyer.Token, new
        {
            factoryId = f, typeCode = "procurement.supplier_po", mode = "form",
            data = new { supplier = "ABC Textiles", poNumber = poNo, poDate = Today, currency = "USD", deliveryDate = Today,
                items = new[] { new { itemCode = "FAB-07", description = "Fleece", unit = "kg", quantity = 100, unitPrice = 5 } } },
        });
        Is(HttpStatusCode.Created, po);
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(po)}/submit", buyer.Token, new { }));
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(po)}/approve", manager.Token, new { }));
        var grn = await Send(HttpMethod.Post, "/api/documents", store.Token, new
        {
            factoryId = f, typeCode = "store.grn", mode = "form",
            data = new { supplier = "ABC Textiles", challanNo = $"CH-{Guid.NewGuid():N}"[..12], poReference = poNo, receivedOn = Today,
                items = new[] { new { itemCode = "FAB-07", itemName = "Fleece", category = "FABRIC", unit = "kg", receivedQty = 90, acceptedQty = 80, rejectedQty = 10 } } },
        });
        Is(HttpStatusCode.Created, grn);
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(grn)}/submit", store.Token, new { }));
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(grn)}/approve", manager.Token, new { }));

        // A bill for all 100 kg: more than was accepted, so it is flagged before payment.
        var billNo = $"BILL-{Guid.NewGuid():N}"[..14];
        var bill = await Send(HttpMethod.Post, "/api/documents", accounts.Token, new
        {
            factoryId = f, typeCode = "accounts.supplier_bill", mode = "form",
            data = new { supplier = "ABC Textiles", billNo, billDate = Today, supplierPoNumber = poNo, currency = "USD",
                lines = new[] { new { itemCode = "FAB-07", description = "Fleece", unit = "kg", quantity = 100, unitPrice = 5 } } },
        });
        Is(HttpStatusCode.Created, bill);
        Assert.Equal(500m, bill.Body.GetProperty("data").GetProperty("totalValue").GetDecimal());
        Assert.Contains("billed_over_received", Codes(bill, "warnings"));
        Assert.DoesNotContain("over_po_value", Codes(bill, "warnings"));

        // A cheque voucher above the bill, without a cheque number.
        var voucher = await Send(HttpMethod.Post, "/api/documents", accounts.Token, new
        {
            factoryId = f, typeCode = "accounts.payment_voucher", mode = "form",
            data = new { voucherNo = $"PV-{Guid.NewGuid():N}"[..12], voucherDate = Today, payee = "ABC Textiles", paymentMethod = "CHEQUE",
                currency = "USD", amount = 600, purpose = "Fleece for order X", billReference = billNo, bankAccount = "City Bank 0123" },
        });
        Is(HttpStatusCode.Created, voucher);
        Assert.Contains("over_bill", Codes(voucher, "warnings"));
        Assert.Contains("bill_not_approved", Codes(voucher, "warnings"));
        Assert.Contains(voucher.Body.GetProperty("checks").GetProperty("missing").EnumerateArray(), m => m.GetProperty("field").GetString() == "chequeNo");
        Assert.Equal("REVIEW_AND_APPROVE", voucher.Body.GetProperty("document").GetProperty("approvalLevel").GetString());

        // A salary sheet: gross and net calculated; an unknown worker and the missing payroll input are reported.
        var salary = await Send(HttpMethod.Post, "/api/documents", accounts.Token, new
        {
            factoryId = f, typeCode = "accounts.salary_sheet", mode = "form", periodFrom = Today, periodTo = Today,
            data = new { rows = new[] { new { workerCode = "W-NOBODY", presentDays = 1, basic = 500, allowances = 50, otHours = 2, otRate = 25, deductions = 20 } } },
        });
        Is(HttpStatusCode.Created, salary);
        var row = salary.Body.GetProperty("data").GetProperty("rows")[0];
        Assert.Equal(600m, row.GetProperty("gross").GetDecimal());
        Assert.Equal(580m, row.GetProperty("net").GetDecimal());
        Assert.Contains("unknown_worker", Codes(salary, "errors"));
        Assert.Contains("no_payroll_input", Codes(salary, "warnings"));

        // The accounts officer approves nothing and prepares no other department's documents.
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(bill)}/submit", accounts.Token, new { }));
        Is(HttpStatusCode.Forbidden, await Send(HttpMethod.Post, $"/api/documents/{Id(bill)}/approve", accounts.Token, new { }));
        Assert.True((await Send(HttpMethod.Post, "/api/documents", accounts.Token, new { factoryId = f, typeCode = "procurement.supplier_po", mode = "form", data = new { } })).Status
            is HttpStatusCode.Forbidden or HttpStatusCode.NotFound);
    }

    [DockerFact]
    public async Task Licenses_are_registered_flagged_before_expiry_and_reminders_go_out_once_per_step()
    {
        var (f, _) = await NewFactory();
        var compliance = await NewPerson(R.ComplianceOfficer, f);
        var manager = await NewPerson(R.FactoryManager, f);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6));
        static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        async Task<string> License(string name, DateOnly expires, string no)
        {
            var r = await Send(HttpMethod.Post, "/api/documents", compliance.Token, new
            {
                factoryId = f, typeCode = "compliance.license", mode = "form",
                data = new { licenseType = "FIRE_LICENSE", name, licenseNo = no, issuingAuthority = "Fire Service & Civil Defence",
                    issuedOn = Iso(expires.AddYears(-1) < today ? expires.AddYears(-1) : today.AddDays(-1)), expiresOn = Iso(expires), responsible = "Admin office" },
            });
            Is(HttpStatusCode.Created, r);
            Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(r)}/submit", compliance.Token, new { }));
            Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(r)}/approve", manager.Token, new { }));
            return Id(r);
        }

        // A fire license 10 days from expiry is flagged on the document itself.
        var soon = await License("Fire license", today.AddDays(10), "FL-1001");
        var expired = await License("Boiler certificate", today.AddDays(-3), "BC-77");
        Assert.Contains("license_due_soon", Codes(await Send(HttpMethod.Get, $"/api/documents/{soon}", compliance.Token), "warnings"));

        // The automation reminds compliance and the approvers once per step (here: the 15-day step and expired).
        await Db(async db =>
        {
            using var scope = Api.Services.CreateScope();
            var sp = scope.ServiceProvider;
            await BunonBrain.Infrastructure.Documents.DocumentAutomationWorker.LicenseRemindersAsync(
                sp.GetRequiredService<BunonBrainDbContext>(), sp.GetRequiredService<BunonBrain.Infrastructure.Documents.DocumentNotifier>(), f, today, default);
            await BunonBrain.Infrastructure.Documents.DocumentAutomationWorker.LicenseRemindersAsync(
                sp.GetRequiredService<BunonBrainDbContext>(), sp.GetRequiredService<BunonBrain.Infrastructure.Documents.DocumentNotifier>(), f, today, default);
            Assert.Equal(1, await db.UserNotifications.CountAsync(n => n.UserId == compliance.Id && n.DedupKey == $"license:{soon}:15"));
            Assert.Equal(1, await db.UserNotifications.CountAsync(n => n.UserId == manager.Id && n.DedupKey == $"license:{expired}:expired"));
        });

        // A renewal replaces the old license in the register; the register shows days left and status.
        await License("Fire license", today.AddYears(1), "FL-1001");
        var register = await Send(HttpMethod.Post, "/api/documents", compliance.Token, new { factoryId = f, typeCode = "compliance.expiry_register", periodFrom = Iso(today) });
        Is(HttpStatusCode.Created, register);
        var rows = register.Body.GetProperty("data").GetProperty("rows").EnumerateArray().ToList();
        var fire = Assert.Single(rows, r => r.GetProperty("name").GetString() == "Fire license");
        Assert.Equal("VALID", fire.GetProperty("status").GetString());
        Assert.Equal("EXPIRED", rows.Single(r => r.GetProperty("name").GetString() == "Boiler certificate").GetProperty("status").GetString());
        Assert.Equal(1, register.Body.GetProperty("data").GetProperty("expired").GetInt32());
    }

    [DockerFact]
    public async Task Gate_passes_track_returnable_goods_and_the_register_lists_what_is_still_out()
    {
        var (f, _) = await NewFactory();
        var store = await NewPerson(R.StoreOfficer, f);
        var manager = await NewPerson(R.FactoryManager, f);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6));
        static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        object Items(int qty, int returned) => new[] { new { description = "Sewing machine for repair", unit = "pcs", quantity = qty, returnedQty = returned } };

        // A returnable pass needs a return date; more can't come back than went out.
        var noDate = await Send(HttpMethod.Post, "/api/documents", store.Token, new
        {
            factoryId = f, typeCode = "store.gate_pass", mode = "form",
            data = new { passNo = $"GP-{Guid.NewGuid():N}"[..12], passDate = Iso(today), direction = "OUT", passType = "RETURNABLE", party = "Juki service centre",
                purpose = "Repair", items = Items(2, 3) },
        });
        Is(HttpStatusCode.Created, noDate);
        Assert.Contains(noDate.Body.GetProperty("checks").GetProperty("missing").EnumerateArray(), m => m.GetProperty("field").GetString() == "expectedReturnDate");
        Assert.Contains("returned_exceeds_sent", Codes(noDate, "errors"));

        // Two machines went out five days ago, due back yesterday; one is back.
        var late = await Send(HttpMethod.Post, "/api/documents", store.Token, new
        {
            factoryId = f, typeCode = "store.gate_pass", mode = "form",
            data = new { passNo = $"GP-{Guid.NewGuid():N}"[..12], passDate = Iso(today.AddDays(-5)), direction = "OUT", passType = "RETURNABLE", party = "Juki service centre",
                purpose = "Repair", expectedReturnDate = Iso(today.AddDays(-1)), items = Items(2, 1), checkedAtGate = true, checkedBy = "Guard Rahim" },
        });
        Is(HttpStatusCode.Created, late);
        Assert.Equal(1m, late.Body.GetProperty("data").GetProperty("outstanding").GetDecimal());
        Assert.Contains("return_overdue", Codes(late, "warnings"));
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(late)}/submit", store.Token, new { }));
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(late)}/approve", manager.Token, new { }));

        // The gate register shows it as overdue.
        var register = await Send(HttpMethod.Post, "/api/documents", store.Token, new { factoryId = f, typeCode = "store.gate_register", periodFrom = Iso(today) });
        Is(HttpStatusCode.Created, register);
        var data = register.Body.GetProperty("data");
        Assert.Equal(1, data.GetProperty("overdue").GetInt32());
        Assert.Equal("OVERDUE", data.GetProperty("rows")[0].GetProperty("status").GetString());
    }

    [DockerFact]
    public async Task Maintenance_records_breakdowns_plans_preventive_work_and_reminds_before_it_is_due()
    {
        var (f, _) = await NewFactory();
        var maint = await NewPerson(R.MaintenanceOfficer, f);
        var manager = await NewPerson(R.FactoryManager, f);
        var devices = await NewPerson(R.DeviceAdmin, f);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6));
        static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var machine = $"M-{Guid.NewGuid():N}"[..8].ToUpperInvariant();
        await Db(async db => { db.Machines.Add(new Machine { FactoryId = f, Code = machine, MachineType = "Single needle lockstitch", Brand = "Juki" }); await db.SaveChangesAsync(); });

        async Task<Reply> Create(string type, object data)
        {
            var r = await Send(HttpMethod.Post, "/api/documents", maint.Token, new { factoryId = f, typeCode = type, mode = "form", data });
            Is(HttpStatusCode.Created, r);
            return r;
        }
        async Task Approve(Reply r)
        {
            Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(r)}/submit", maint.Token, new { }));
            Is(HttpStatusCode.Forbidden, await Send(HttpMethod.Post, $"/api/documents/{Id(r)}/approve", maint.Token, new { }));
            Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(r)}/approve", manager.Token, new { }));
        }

        // A breakdown needs its cause and downtime; the machine details come from the register.
        var incomplete = await Create("maintenance.record", new { machineCode = machine.ToLowerInvariant(), maintenanceType = "BREAKDOWN", maintenanceDate = Iso(today),
            technician = "Mechanic Selim", problem = "Thread breaking", actionTaken = "Replaced the hook" });
        var missing = incomplete.Body.GetProperty("checks").GetProperty("missing").EnumerateArray().Select(m => m.GetProperty("field").GetString()).ToList();
        Assert.Contains("breakdownCause", missing);
        Assert.Contains("downtimeMinutes", missing);
        Assert.Equal("Single needle lockstitch", incomplete.Body.GetProperty("data").GetProperty("machineType").GetString());
        Assert.Equal("maintenance", incomplete.Body.GetProperty("document").GetProperty("category").GetString());
        var breakdown = await Create("maintenance.record", new { machineCode = machine, maintenanceType = "BREAKDOWN", maintenanceDate = Iso(today), breakdownCause = "MECHANICAL",
            downtimeMinutes = 45, technician = "Mechanic Selim", problem = "Thread breaking", actionTaken = "Replaced the hook",
            parts = new[] { new { part = "Rotary hook", quantity = 1, cost = 850 } } });
        Assert.Equal(850m, breakdown.Body.GetProperty("data").GetProperty("partsCost").GetDecimal());
        await Approve(breakdown);

        // The IT / device administrator no longer sees maintenance documents.
        Is(HttpStatusCode.NotFound, await Send(HttpMethod.Get, $"/api/documents/{Id(breakdown)}", devices.Token));

        // A plan: unknown machines and the same task twice are refused.
        var bad = await Create("maintenance.pm_plan", new { planNo = $"PM-{Guid.NewGuid():N}"[..12], effectiveFrom = Iso(today.AddDays(-60)),
            tasks = new[] { new { machineCode = "M-NOWHERE", task = "Oil", frequency = "MONTHLY" }, new { machineCode = machine, task = "Oil", frequency = "MONTHLY" },
                            new { machineCode = machine, task = "oil", frequency = "WEEKLY" } } });
        Assert.Contains("unknown_machine", Codes(bad, "errors"));
        Assert.Contains("duplicate_task", Codes(bad, "errors"));

        // Oiling was last done 40 days ago (monthly: overdue); the belt check is yearly and due within a week.
        var plan = await Create("maintenance.pm_plan", new { planNo = $"PM-{Guid.NewGuid():N}"[..12], effectiveFrom = Iso(today.AddDays(-60)), responsible = "Maintenance in-charge",
            tasks = new[] { new { machineCode = machine, task = "Oil and clean", frequency = "MONTHLY", lastDoneOn = Iso(today.AddDays(-40)) },
                            new { machineCode = machine, task = "Belt check", frequency = "YEARLY", lastDoneOn = Iso(today.AddDays(-360)) } } });
        var oilDue = today.AddDays(-40).AddMonths(1);
        Assert.Equal(Iso(oilDue), plan.Body.GetProperty("data").GetProperty("tasks")[0].GetProperty("nextDueOn").GetString());
        Assert.Contains("pm_overdue", Codes(plan, "warnings"));
        await Approve(plan);

        // Reminders go to maintenance once per task, due date and step.
        await Db(async db =>
        {
            for (var i = 0; i < 2; i++)
            {
                using var scope = Api.Services.CreateScope();
                var sp = scope.ServiceProvider;
                await BunonBrain.Infrastructure.Documents.DocumentAutomationWorker.MaintenanceRemindersAsync(
                    sp.GetRequiredService<BunonBrainDbContext>(), sp.GetRequiredService<BunonBrain.Infrastructure.Documents.DocumentNotifier>(), f, today, default);
            }
            var key = BunonBrain.Application.Documents.MaintenancePlan.TaskKey(machine, "Oil and clean");
            Assert.Equal(1, await db.UserNotifications.CountAsync(n => n.UserId == maint.Id && n.DedupKey == $"pm:{f}:{key}:{oilDue:yyyyMMdd}:overdue"));
            Assert.Equal(1, await db.UserNotifications.CountAsync(n => n.UserId == maint.Id && n.Kind == "maintenance.due" && n.DedupKey!.EndsWith(":due")));
            Assert.Equal(0, await db.UserNotifications.CountAsync(n => n.UserId == devices.Id && n.Kind == "maintenance.due"));
        });

        // The oiling is done today (the task name in any case): the register moves its due date a month on.
        var oiled = await Create("maintenance.record", new { machineCode = machine, maintenanceType = "PREVENTIVE", maintenanceDate = Iso(today), pmTask = "OIL AND CLEAN",
            technician = "Mechanic Selim", actionTaken = "Oiled and cleaned" });
        await Approve(oiled);
        var register = await Send(HttpMethod.Post, "/api/documents", maint.Token, new { factoryId = f, typeCode = "maintenance.downtime_register", periodFrom = Iso(today.AddDays(-6)), periodTo = Iso(today) });
        Is(HttpStatusCode.Created, register);
        var data = register.Body.GetProperty("data");
        Assert.Equal(1, data.GetProperty("breakdowns").GetInt32());
        Assert.Equal(45m, data.GetProperty("downtimeMinutes").GetDecimal());
        Assert.Equal("MECHANICAL", data.GetProperty("byCause")[0].GetProperty("cause").GetString());
        Assert.Equal(0, data.GetProperty("pmOverdue").GetInt32());
        Assert.Equal(1, data.GetProperty("pmDueSoon").GetInt32());
        var oil = data.GetProperty("pm").EnumerateArray().Single(r => r.GetProperty("task").GetString() == "Oil and clean");
        Assert.Equal(Iso(today.AddMonths(1)), oil.GetProperty("nextDue").GetString());
        Assert.Equal("OK", oil.GetProperty("status").GetString());

        // Spare parts: a breakdown request needs its machine; parts the store doesn't hold have to be bought.
        var spares = await Create("maintenance.spare_requisition", new { reqNo = $"SR-{Guid.NewGuid():N}"[..12], requestedOn = Iso(today), purpose = "BREAKDOWN",
            items = new[] { new { itemCode = "SP-HOOK-NONE", description = "Rotary hook", unit = "pcs", quantity = 2, unitCost = 850 } } });
        Assert.Contains(spares.Body.GetProperty("checks").GetProperty("missing").EnumerateArray(), m => m.GetProperty("field").GetString() == "machineCode");
        Assert.Contains("not_in_store", Codes(spares, "warnings"));
        Assert.Equal(1700m, spares.Body.GetProperty("data").GetProperty("totalAmount").GetDecimal());
    }

    [DockerFact]
    public async Task Security_checks_goods_against_approved_gate_passes_and_keeps_the_visitor_register()
    {
        var (f, _) = await NewFactory();
        var store = await NewPerson(R.StoreOfficer, f);
        var manager = await NewPerson(R.FactoryManager, f);
        var guard = await NewPerson(R.SecurityOfficer, f);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6));
        static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        async Task<string> Pass(string no, bool approve)
        {
            var r = await Send(HttpMethod.Post, "/api/documents", store.Token, new
            {
                factoryId = f, typeCode = "store.gate_pass", mode = "form",
                data = new { passNo = no, passDate = Iso(today), direction = "OUT", passType = "RETURNABLE", party = "Juki service centre", purpose = "Repair",
                    expectedReturnDate = Iso(today.AddDays(7)), items = new[] { new { description = "Sewing machine", unit = "pcs", quantity = 3 } } },
            });
            Is(HttpStatusCode.Created, r);
            if (approve)
            {
                Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(r)}/submit", store.Token, new { }));
                Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(r)}/approve", manager.Token, new { }));
            }
            return Id(r);
        }
        var approved = $"GP-{Guid.NewGuid():N}"[..12].ToUpperInvariant();
        var draft = $"GP-{Guid.NewGuid():N}"[..12].ToUpperInvariant();
        var approvedId = await Pass(approved, approve: true);
        await Pass(draft, approve: false);

        // Security can't open store documents, but can look up what the gate needs from a pass.
        Is(HttpStatusCode.NotFound, await Send(HttpMethod.Get, $"/api/documents/{approvedId}", guard.Token));
        var lookup = await Send(HttpMethod.Get, $"/api/documents/lookup?factoryId={f}&lookup=gate_pass&key={approved.ToLowerInvariant()}", guard.Token);
        Is(HttpStatusCode.OK, lookup);
        Assert.Equal(3m, lookup.Body.GetProperty("values").GetProperty("expectedQty").GetDecimal());

        // The day's gate log: one pass counted short, one not approved, one that doesn't exist, a bad time.
        var log = await Send(HttpMethod.Post, "/api/documents", guard.Token, new
        {
            factoryId = f, typeCode = "security.gate_log", mode = "form", periodFrom = Iso(today),
            data = new
            {
                movements = new object[]
                {
                    new { passNo = approved.ToLowerInvariant(), direction = "OUT", time = "10:15", countedQty = 2, checkedBy = "Guard Rahim" },
                    new { passNo = draft, direction = "OUT", time = "11:00", countedQty = 3, checkedBy = "Guard Rahim" },
                    new { passNo = "GP-NOWHERE", direction = "OUT", time = "25:00", countedQty = 1, checkedBy = "Guard Rahim" },
                },
            },
        });
        Is(HttpStatusCode.Created, log);
        Assert.Contains("count_mismatch", Codes(log, "warnings"));
        Assert.Contains("pass_not_approved", Codes(log, "warnings"));
        Assert.Contains("pass_not_found", Codes(log, "errors"));
        Assert.Contains("not_a_time", Codes(log, "errors"));
        var data = log.Body.GetProperty("data");
        Assert.Equal("MISMATCH", data.GetProperty("movements")[0].GetProperty("check").GetString());
        Assert.Equal("Juki service centre", data.GetProperty("movements")[0].GetProperty("party").GetString());
        Assert.Equal(1, data.GetProperty("mismatches").GetInt32());
        Assert.Equal(2, data.GetProperty("notApproved").GetInt32());

        // Corrected, it is filed on submission; the store's gate register shows the check.
        Is(HttpStatusCode.OK, await Send(HttpMethod.Put, $"/api/documents/{Id(log)}", guard.Token, new
        {
            data = new { movements = new[] { new { passNo = approved, direction = "OUT", time = "10:15", countedQty = 3, checkedBy = "Guard Rahim" } } },
        }));
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(log)}/submit", guard.Token, new { }));
        var register = await Send(HttpMethod.Post, "/api/documents", store.Token, new { factoryId = f, typeCode = "store.gate_register", periodFrom = Iso(today) });
        Is(HttpStatusCode.Created, register);
        var row = register.Body.GetProperty("data").GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("passNo").GetString() == approved);
        Assert.StartsWith("OUT", row.GetProperty("gateChecked").GetString());

        // A second outgoing log of the same pass is flagged.
        var again = await Send(HttpMethod.Post, "/api/documents", guard.Token, new
        {
            factoryId = f, typeCode = "security.gate_log", mode = "form", periodFrom = Iso(today.AddDays(-1)),
            data = new { movements = new[] { new { passNo = approved, direction = "OUT", time = "09:00", countedQty = 3, checkedBy = "Guard Karim" } } },
        });
        Is(HttpStatusCode.Created, again);
        Assert.Contains("already_out", Codes(again, "warnings"));
        Assert.Contains("pass_date_differs", Codes(again, "warnings"));

        // Visitor register: out before in is refused; a visitor not signed out is counted.
        var visitors = await Send(HttpMethod.Post, "/api/documents", guard.Token, new
        {
            factoryId = f, typeCode = "security.visitor_log", mode = "form", periodFrom = Iso(today),
            data = new
            {
                visitors = new object[]
                {
                    new { name = "Buyer QA", company = "H&M", purpose = "Inline audit", host = "QC manager", timeIn = "09:30", timeOut = "09:00", badgeNo = "V-1" },
                    new { name = "Mechanic", company = "Juki", purpose = "Machine service", host = "Maintenance", timeIn = "10:00", badgeNo = "V-2" },
                },
            },
        });
        Is(HttpStatusCode.Created, visitors);
        Assert.Contains("time_order", Codes(visitors, "errors"));
        Assert.Equal(1, visitors.Body.GetProperty("data").GetProperty("stillInside").GetInt32());

        // Security approves nothing and prepares no store documents.
        Assert.True((await Send(HttpMethod.Post, "/api/documents", guard.Token, new { factoryId = f, typeCode = "store.gate_pass", mode = "form", data = new { } })).Status
            is HttpStatusCode.Forbidden or HttpStatusCode.NotFound);
    }

    [DockerFact]
    public async Task Fabric_is_scored_with_the_four_point_system_per_roll_and_per_lot()
    {
        var (f, _) = await NewFactory();
        var qc = await NewPerson(R.QcOfficer, f);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6));
        static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        // Roll 1: 100 yd × 60 in, 5 × 1 pt + 2 × 4 pt = 13 points → 13 × 3600 / 6000 = 7.8.
        // Roll 2: 50 yd × 58 in (ticket 60), 10 × 4 pt = 40 points → 40 × 3600 / 2900 = 49.7 (fails 40).
        var r = await Send(HttpMethod.Post, "/api/documents", qc.Token, new
        {
            factoryId = f, typeCode = "qc.fabric_inspection", mode = "form",
            data = new
            {
                reportNo = $"FI-{Guid.NewGuid():N}"[..12], inspectionDate = Iso(today), supplier = "ABC Textiles", fabric = "Single jersey 160 GSM", color = "Navy",
                rollsReceived = 30, inspector = "QC Shirin",
                rolls = new object[]
                {
                    new { rollNumber = "R-1", ticketLengthYd = 100, actualLengthYd = 100, ticketWidthIn = 60, cuttableWidthIn = 60, points1 = 5, points4 = 2 },
                    new { rollNumber = "R-2", ticketLengthYd = 52, actualLengthYd = 50, ticketWidthIn = 60, cuttableWidthIn = 58, points4 = 10 },
                },
            },
        });
        Is(HttpStatusCode.Created, r);
        var data = r.Body.GetProperty("data");
        var rolls = data.GetProperty("rolls");
        Assert.Equal(13, rolls[0].GetProperty("points").GetInt32());
        Assert.Equal(7.8m, rolls[0].GetProperty("pointsPer100").GetDecimal());
        Assert.Equal("PASS", rolls[0].GetProperty("result").GetString());
        Assert.Equal(49.7m, rolls[1].GetProperty("pointsPer100").GetDecimal());
        Assert.Equal("FAIL", rolls[1].GetProperty("result").GetString());
        // Lot: 53 points over 6000 + 2900 sq in·yd → 21.4, passes with a failed roll; 2 of 30 rolls is under 10 %.
        Assert.Equal(21.4m, data.GetProperty("averagePer100").GetDecimal());
        Assert.Equal("PASS (rolls failed)", data.GetProperty("lotResult").GetString());
        Assert.Equal(1, data.GetProperty("rollsFailed").GetInt32());
        var warnings = Codes(r, "warnings");
        foreach (var code in new[] { "roll_failed", "short_length", "short_width", "sample_too_small" }) Assert.Contains(code, warnings);
        Assert.DoesNotContain("lot_failed", warnings);
    }

    [DockerFact]
    public async Task Samples_are_tracked_until_the_buyer_decides_and_orders_without_pp_approval_are_flagged()
    {
        var (f, _) = await NewFactory();
        var merch = await NewPerson(R.Merchandiser, f);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6));
        static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var po = $"PO-{Guid.NewGuid():N}"[..12].ToUpperInvariant();
        await Db(async db =>
        {
            db.MerchOrders.Add(new MerchOrder { FactoryId = f, Reference = $"MO-{Guid.NewGuid():N}"[..12], Buyer = "H&M", BuyerKey = "h&m", BuyerOrderNumber = po,
                StyleRef = "TS-101", DeliveryDate = today.AddDays(30), CreatedByEmail = "test@documents.test" });
            await db.SaveChangesAsync();
        });

        async Task<Reply> Sample(object data)
        {
            var r = await Send(HttpMethod.Post, "/api/documents", merch.Token, new { factoryId = f, typeCode = "merch.sample", mode = "form", data });
            Is(HttpStatusCode.Created, r);
            return r;
        }

        // A rejected lab dip needs the decision date and the buyer's comments; the buyer and style come from the order.
        var rejected = await Sample(new { sampleRef = $"S-{Guid.NewGuid():N}"[..10], buyerPo = po.ToLowerInvariant(), sampleType = "LAB_DIP", round = 1, color = "Navy",
            sentOn = Iso(today.AddDays(-10)), buyerStatus = "REJECTED" });
        var missing = rejected.Body.GetProperty("checks").GetProperty("missing").EnumerateArray().Select(m => m.GetProperty("field").GetString()).ToList();
        Assert.Contains("decisionOn", missing);
        Assert.Contains("buyerComments", missing);
        Assert.Equal("H&M", rejected.Body.GetProperty("data").GetProperty("buyer").GetString());
        Assert.Equal("TS-101", rejected.Body.GetProperty("data").GetProperty("style").GetString());

        // A PP sample waiting past its reply date is flagged; filed on submission.
        var pp = await Sample(new { sampleRef = $"S-{Guid.NewGuid():N}"[..10], buyerPo = po, sampleType = "PP", round = 1, color = "Navy",
            sentOn = Iso(today.AddDays(-8)), replyDueBy = Iso(today.AddDays(-1)), buyerStatus = "PENDING" });
        Assert.Contains("reply_overdue", Codes(pp, "warnings"));
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(pp)}/submit", merch.Token, new { }));
        Assert.Equal("APPROVED", Status(await Send(HttpMethod.Get, $"/api/documents/{Id(pp)}", merch.Token)));

        // The status report: one sample waiting and overdue, and the order delivering in 30 days has no approved PP sample.
        var report = await Send(HttpMethod.Post, "/api/documents", merch.Token, new { factoryId = f, typeCode = "merch.sample_status", periodFrom = Iso(today) });
        Is(HttpStatusCode.Created, report);
        var data = report.Body.GetProperty("data");
        Assert.Equal(1, data.GetProperty("pending").GetInt32());
        Assert.Equal(1, data.GetProperty("overdue").GetInt32());
        Assert.Equal(1, data.GetProperty("ppMissing").GetInt32());
        Assert.Equal("PENDING", data.GetProperty("ppGaps")[0].GetProperty("ppStatus").GetString());
        Assert.Equal(8, data.GetProperty("rows")[0].GetProperty("daysWaiting").GetInt32());
    }

    [DockerFact]
    public async Task Fire_drills_measure_evacuation_and_flag_slow_drills_missing_people_and_long_gaps()
    {
        var (f, _) = await NewFactory();
        var compliance = await NewPerson(R.ComplianceOfficer, f);
        var manager = await NewPerson(R.FactoryManager, f);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6));
        static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        async Task<Reply> Drill(object data)
        {
            var r = await Send(HttpMethod.Post, "/api/documents", compliance.Token, new { factoryId = f, typeCode = "compliance.fire_drill", mode = "form", data });
            Is(HttpStatusCode.Created, r);
            return r;
        }

        // Eight months ago: a good drill, approved.
        var old = await Drill(new { drillDate = Iso(today.AddMonths(-8)), drillType = "ANNOUNCED", building = "Main building, floors 1-4", alarmTime = "10:00", allClearTime = "10:02",
            peopleInside = 500, peopleCounted = 500, conductedBy = "Compliance team" });
        Assert.Equal(2m, old.Body.GetProperty("data").GetProperty("evacuationMinutes").GetDecimal());
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(old)}/submit", compliance.Token, new { }));
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(old)}/approve", manager.Token, new { }));

        // Today: 4 minutes and 3 people missing, no corrective action, next drill a year away, eight months after the last.
        var slow = await Drill(new { drillDate = Iso(today), drillType = "UNANNOUNCED", building = "Main building, floors 1-4", alarmTime = "14:00", allClearTime = "14:04",
            peopleInside = 520, peopleCounted = 517, conductedBy = "Compliance team", nextDrillDue = Iso(today.AddYears(1)) });
        var data = slow.Body.GetProperty("data");
        Assert.Equal(4m, data.GetProperty("evacuationMinutes").GetDecimal());
        Assert.Equal(99.4m, data.GetProperty("accountedPct").GetDecimal());
        var warnings = Codes(slow, "warnings");
        foreach (var code in new[] { "evacuation_slow", "people_unaccounted", "next_drill_late", "drill_gap" }) Assert.Contains(code, warnings);
        Assert.Contains(slow.Body.GetProperty("checks").GetProperty("missing").EnumerateArray(), m => m.GetProperty("field").GetString() == "correctiveActions");

        // Everyone out before the alarm is refused.
        var wrong = await Drill(new { drillDate = Iso(today), drillType = "ANNOUNCED", building = "B", alarmTime = "10:00", allClearTime = "09:58",
            peopleInside = 10, peopleCounted = 11, conductedBy = "X" });
        Assert.Contains("time_order", Codes(wrong, "errors"));
        Assert.Contains("more_counted_than_inside", Codes(wrong, "errors"));
    }

    [DockerFact]
    public async Task Hr_letters_are_filled_from_the_directory_and_check_wages_cards_and_age()
    {
        var (f, _) = await NewFactory();
        var hr = await NewPerson(R.HrOfficer, f);
        var manager = await NewPerson(R.FactoryManager, f);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6));
        static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var code = $"WH-{Guid.NewGuid():N}"[..10].ToUpperInvariant();
        var joined = today.AddYears(-1);
        await Db(async db =>
        {
            db.Workers.Add(new WorkerProfile { Id = Guid.NewGuid(), WorkerNumber = await TestWorkers.NextNumberAsync(db), FactoryId = f, WorkerCode = code, FullName = "Rahima Khatun",
                Designation = "Sewing Operator", Grade = "7", JoinedOn = joined, DateOfBirth = joined.AddYears(-17) });
            await db.SaveChangesAsync();
        });

        async Task<Reply> Create(string type, object data)
        {
            var r = await Send(HttpMethod.Post, "/api/documents", hr.Token, new { factoryId = f, typeCode = type, mode = "form", data });
            Is(HttpStatusCode.Created, r);
            return r;
        }

        // Appointment letter: details from the directory; a wage below the minimum and a low house rent are flagged.
        var letter = await Create("hr.appointment_letter", new { letterNo = $"AL-{Guid.NewGuid():N}"[..10], workerCode = code.ToLowerInvariant(), issueDate = Iso(today),
            probationMonths = 3, basic = 6000, houseRent = 2000, medical = 750, conveyance = 450, food = 1250 });
        var data = letter.Body.GetProperty("data");
        Assert.Equal("Rahima Khatun", data.GetProperty("fullName").GetString());
        Assert.Equal("Sewing Operator", data.GetProperty("designation").GetString());
        Assert.Equal(Iso(joined), data.GetProperty("joinedOn").GetString());
        Assert.Equal(10450m, data.GetProperty("gross").GetDecimal());
        Assert.Contains("below_minimum_wage", Codes(letter, "warnings"));
        Assert.Contains("house_rent_low", Codes(letter, "warnings"));

        // ID card: an approved card makes a second one for the same worker flagged.
        var card = await Create("hr.id_card", new { cardNo = $"ID-{Guid.NewGuid():N}"[..10], workerCode = code, issueDate = Iso(today), validUntil = Iso(today.AddYears(2)), bloodGroup = "B+" });
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(card)}/submit", hr.Token, new { }));
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(card)}/approve", manager.Token, new { }));
        var second = await Create("hr.id_card", new { cardNo = $"ID-{Guid.NewGuid():N}"[..10], workerCode = code, issueDate = Iso(today) });
        Assert.Contains("card_already_issued", Codes(second, "warnings"));

        // Service book: date of birth taken from the directory; 17 at joining is an adolescent worker; one book per worker.
        var book = await Create("hr.service_book", new { workerCode = code, fatherName = "Abdul Karim", motherName = "Rokeya Begum", permanentAddress = "Village, Upazila, District",
            wageHistory = new[] { new { effectiveFrom = Iso(joined), basic = 6700, gross = 12500 }, new { effectiveFrom = Iso(joined.AddMonths(6)), basic = 6700, gross = 12000 } } });
        Assert.Equal(Iso(joined.AddYears(-17)), book.Body.GetProperty("data").GetProperty("dateOfBirth").GetString());
        Assert.Contains("adolescent_at_joining", Codes(book, "warnings"));
        Assert.Contains("wage_reduced", Codes(book, "warnings"));
        var again = await Send(HttpMethod.Post, "/api/documents", hr.Token, new { factoryId = f, typeCode = "hr.service_book", mode = "form",
            data = new { workerCode = code, fatherName = "X", motherName = "Y", permanentAddress = "Z" } });
        Assert.Equal(HttpStatusCode.Conflict, again.Status);

        // An unknown worker is an error.
        var unknown = await Create("hr.id_card", new { cardNo = $"ID-{Guid.NewGuid():N}"[..10], workerCode = "W-NOBODY", issueDate = Iso(today) });
        Assert.Contains("unknown_worker", Codes(unknown, "errors"));
    }

    [DockerFact]
    public async Task The_approved_supplier_list_fills_and_checks_the_supplier_of_purchasing_documents()
    {
        var (f, _) = await NewFactory();
        var buyer = await NewPerson(R.ProcurementOfficer, f);
        var manager = await NewPerson(R.FactoryManager, f);
        var store = await NewPerson(R.StoreOfficer, f);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6));
        static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var t = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        async Task<Reply> Create(Person who, string type, object data)
        {
            var r = await Send(HttpMethod.Post, "/api/documents", who.Token, new { factoryId = f, typeCode = type, mode = "form", data });
            Is(HttpStatusCode.Created, r);
            return r;
        }
        object Po(string supplier) => new { supplier, poNumber = $"SPO-{Guid.NewGuid():N}"[..12], poDate = Iso(today), currency = "USD", deliveryDate = Iso(today.AddDays(20)),
            items = new[] { new { description = "Fleece", unit = "kg", quantity = 10, unitPrice = 5 } } };

        // No list yet: nothing is flagged.
        Assert.DoesNotContain("supplier_not_registered", Codes(await Create(buyer, "procurement.supplier_po", Po("Anyone Ltd")), "warnings"));

        // Two suppliers registered and approved; one is put on hold (needs a reason).
        async Task Register(string code, string name, string status, string? remarks)
        {
            var r = await Create(buyer, "procurement.supplier", new { supplierCode = code, name, category = "FABRIC", status, currency = "USD", paymentTerms = "LC 90 days",
                email = "sales@example.com", remarks });
            Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(r)}/submit", buyer.Token, new { }));
            Is(HttpStatusCode.Forbidden, await Send(HttpMethod.Post, $"/api/documents/{Id(r)}/approve", buyer.Token, new { }));
            Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(r)}/approve", manager.Token, new { }));
        }
        var noReason = await Create(buyer, "procurement.supplier", new { supplierCode = $"X-{t}", name = "Hold Co", category = "TRIMS", status = "ON_HOLD", email = "not-an-email" });
        Assert.Contains("not_an_email", Codes(noReason, "errors"));
        Assert.Contains(noReason.Body.GetProperty("checks").GetProperty("missing").EnumerateArray(), m => m.GetProperty("field").GetString() == "remarks");
        await Register($"S1-{t}", $"ABC Textiles {t}", "ACTIVE", null);
        await Register($"S2-{t}", $"Slow Trims {t}", "ON_HOLD", "Late deliveries in October");

        // The same name again is flagged.
        Assert.Contains("supplier_already_registered", Codes(await Create(buyer, "procurement.supplier",
            new { supplierCode = $"S3-{t}", name = $"abc  textiles {t.ToLowerInvariant()}", category = "FABRIC", status = "ACTIVE" }), "warnings"));

        // By code: the registered name is filled in. Not on the list, or on hold: flagged.
        var byCode = await Create(buyer, "procurement.supplier_po", Po($"s1-{t.ToLowerInvariant()}"));
        Assert.Equal($"ABC Textiles {t}", byCode.Body.GetProperty("data").GetProperty("supplier").GetString());
        Assert.DoesNotContain("supplier_not_registered", Codes(byCode, "warnings"));
        Assert.Contains("supplier_not_registered", Codes(await Create(buyer, "procurement.supplier_po", Po("Unknown Mills")), "warnings"));
        Assert.Contains("supplier_on_hold", Codes(await Create(store, "store.grn", new { supplier = $"Slow Trims {t}", challanNo = $"CH-{Guid.NewGuid():N}"[..10], receivedOn = Iso(today),
            items = new[] { new { itemCode = "TR-01", itemName = "Button", unit = "pcs", receivedQty = 10, acceptedQty = 10 } } }), "warnings"));

        // The store can look a supplier up; the lookup gives the name, currency and terms.
        var lookup = await Send(HttpMethod.Get, $"/api/documents/lookup?factoryId={f}&lookup=supplier&key=S1-{t}", store.Token);
        Is(HttpStatusCode.OK, lookup);
        var v = lookup.Body.GetProperty("values");
        Assert.Equal($"ABC Textiles {t}", v.GetProperty("supplier").GetString());
        Assert.Equal("LC 90 days", v.GetProperty("paymentTerms").GetString());

        // The register: both suppliers, one PO approved for ABC.
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(byCode)}/submit", buyer.Token, new { }));
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(byCode)}/approve", manager.Token, new { }));
        var register = await Send(HttpMethod.Post, "/api/documents", buyer.Token, new { factoryId = f, typeCode = "procurement.supplier_register", periodFrom = Iso(today) });
        Is(HttpStatusCode.Created, register);
        var data = register.Body.GetProperty("data");
        Assert.Equal(2, data.GetProperty("suppliers").GetInt32());
        Assert.Equal(1, data.GetProperty("onHold").GetInt32());
        var abc = data.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("supplierCode").GetString() == $"S1-{t}");
        Assert.Equal(1, abc.GetProperty("purchaseOrders").GetInt32());
        Assert.Equal(Iso(today), abc.GetProperty("lastPoDate").GetString());
    }

    [DockerFact]
    public async Task Lc_amendments_change_the_terms_checked_and_bills_of_exchange_are_matched_to_invoice_and_lc()
    {
        var (f, _) = await NewFactory();
        var commercial = await NewPerson(R.CommercialOfficer, f);
        var manager = await NewPerson(R.FactoryManager, f);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6));
        static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var lcNo = $"LC-{Guid.NewGuid():N}"[..12];

        async Task<Reply> Create(string type, object data)
        {
            var r = await Send(HttpMethod.Post, "/api/documents", commercial.Token, new { factoryId = f, typeCode = type, mode = "form", data });
            Is(HttpStatusCode.Created, r);
            return r;
        }
        async Task Approve(Reply r)
        {
            Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(r)}/submit", commercial.Token, new { }));
            Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(r)}/approve", manager.Token, new { }));
        }

        // An LC for USD 10,000 ± 5 % and an invoice of 11,000 on it: over the LC value.
        await Approve(await Create("commercial.export_lc", new
        {
            lcNumber = lcNo, issueDate = Iso(today.AddDays(-30)), buyer = "Nordic Wear AB", issuingBank = "Nordea", currency = "USD", lcValue = 10000, tolerancePct = 5,
            latestShipmentDate = Iso(today.AddDays(10)), expiryDate = Iso(today.AddDays(30)), presentationDays = 21,
        }));
        var invNo = $"INV-{Guid.NewGuid():N}"[..14];
        object Invoice() => new { invoiceNo = invNo, invoiceDate = Iso(today), buyer = "Nordic Wear AB", poNumber = "PO-1", currency = "USD", lcNumber = lcNo,
            lines = new[] { new { description = "Tee", quantity = 2000, unitPrice = 5.5 } } };
        var inv = await Create("commercial.invoice", Invoice());
        Assert.Contains("over_lc_value", Codes(inv, "warnings"));

        // An amendment of an LC nobody recorded is an error; one changing nothing needs a change.
        Assert.Contains("lc_not_found", Codes(await Create("commercial.lc_amendment", new { amendmentNo = "01", lcNumber = "LC-NOWHERE", amendmentDate = Iso(today),
            acceptance = "ACCEPTED", newLcValue = 12000 }), "errors"));
        var empty = await Create("commercial.lc_amendment", new { amendmentNo = "00", lcNumber = lcNo, amendmentDate = Iso(today), acceptance = "ACCEPTED" });
        Assert.Contains(empty.Body.GetProperty("checks").GetProperty("missing").EnumerateArray(), m => m.GetProperty("field").GetString() == "otherChanges");

        // A pending amendment to 12,000 changes nothing yet; the earlier value is shown.
        var amd = await Create("commercial.lc_amendment", new { amendmentNo = "01", lcNumber = lcNo.ToLowerInvariant(), amendmentDate = Iso(today), acceptance = "PENDING", newLcValue = 12000 });
        Assert.Contains("amendment_pending", Codes(amd, "warnings"));
        Assert.Equal(10000m, amd.Body.GetProperty("data").GetProperty("previousLcValue").GetDecimal());
        Assert.Equal(lcNo, amd.Body.GetProperty("data").GetProperty("lcNumber").GetString());

        // Accepted and approved: the invoice now fits the amended LC (12,600 with tolerance).
        Is(HttpStatusCode.OK, await Send(HttpMethod.Put, $"/api/documents/{Id(amd)}", commercial.Token,
            new { data = new { amendmentNo = "01", lcNumber = lcNo, amendmentDate = Iso(today), acceptance = "ACCEPTED", newLcValue = 12000 } }));
        await Approve(amd);
        var resaved = await Send(HttpMethod.Put, $"/api/documents/{Id(inv)}", commercial.Token, new { data = Invoice() });
        Is(HttpStatusCode.OK, resaved);
        Assert.DoesNotContain("over_lc_value", Codes(resaved, "warnings"));

        // The same amendment number on the same LC is a duplicate.
        Is(HttpStatusCode.Conflict, await Send(HttpMethod.Post, "/api/documents", commercial.Token, new { factoryId = f, typeCode = "commercial.lc_amendment", mode = "form",
            data = new { amendmentNo = "01", lcNumber = lcNo, amendmentDate = Iso(today), acceptance = "ACCEPTED", newExpiryDate = Iso(today.AddDays(40)) } }), "duplicate_document");

        // Bill of exchange: drawn on the buyer, for another amount, usance without days; the LC comes from the invoice.
        var bill = await Create("commercial.bill_of_exchange", new { billNo = $"BOE-{Guid.NewGuid():N}"[..12], billDate = Iso(today), invoiceNo = invNo, drawee = "Nordic Wear AB",
            currency = "USD", amount = 10500, tenor = "USANCE" });
        var warnings = Codes(bill, "warnings");
        Assert.Contains("drawn_on_applicant", warnings);
        Assert.Contains("amount_mismatch", warnings);
        Assert.Equal(lcNo, bill.Body.GetProperty("data").GetProperty("lcNumber").GetString());
        Assert.Contains(bill.Body.GetProperty("checks").GetProperty("missing").EnumerateArray(), m => m.GetProperty("field").GetString() == "usanceDays");
        Assert.Contains("invoice_already_drawn", Codes(await Create("commercial.bill_of_exchange", new { billNo = $"BOE-{Guid.NewGuid():N}"[..12], billDate = Iso(today),
            invoiceNo = invNo, drawee = "Nordea", currency = "USD", amount = 11000, tenor = "AT_SIGHT" }), "warnings"));

        // The LC position uses the amended value.
        var position = await Send(HttpMethod.Post, "/api/documents", commercial.Token, new { factoryId = f, typeCode = "commercial.lc_position", periodFrom = Iso(today) });
        Is(HttpStatusCode.Created, position);
        Assert.Equal(12000m, position.Body.GetProperty("data").GetProperty("rows")[0].GetProperty("lcValue").GetDecimal());
    }

    [DockerFact]
    public async Task Lc_documents_catch_the_usual_bank_discrepancies_and_the_lc_position_adds_up()
    {
        var (f, _) = await NewFactory();
        var commercial = await NewPerson(R.CommercialOfficer, f);
        var controller = await NewPerson(R.DocumentController, f);
        var manager = await NewPerson(R.FactoryManager, f);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6));
        static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var lcNo = $"LC-{Guid.NewGuid():N}"[..12];

        async Task<Reply> Create(string type, object data)
        {
            var r = await Send(HttpMethod.Post, "/api/documents", commercial.Token, new { factoryId = f, typeCode = type, mode = "form", data });
            Is(HttpStatusCode.Created, r);
            return r;
        }
        async Task Approve(Reply r, bool review = false)
        {
            Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(r)}/submit", commercial.Token, new { }));
            if (review) Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(r)}/verify", controller.Token, new { }));
            Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(r)}/approve", manager.Token, new { }));
        }

        // An export LC for USD 10,000 ± 5 %, no partial shipment, latest shipment two days ago.
        var lc = await Create("commercial.export_lc", new
        {
            lcNumber = lcNo, issueDate = Iso(today.AddDays(-30)), buyer = "Nordic Wear AB", issuingBank = "Nordea", currency = "USD", lcValue = 10000, tolerancePct = 5,
            latestShipmentDate = Iso(today.AddDays(-2)), expiryDate = Iso(today.AddDays(20)), presentationDays = 21, partialShipment = "NOT_ALLOWED",
        });
        Assert.Equal(10500m, lc.Body.GetProperty("data").GetProperty("maxValue").GetDecimal());
        Assert.Contains("shipment_date_passed", Codes(lc, "warnings"));
        await Approve(lc);

        // Invoices drawing on it: currency and value beyond the tolerance are flagged.
        var inv1No = $"INV-{Guid.NewGuid():N}"[..14];
        var inv1 = await Create("commercial.invoice", new { invoiceNo = inv1No, invoiceDate = Iso(today), buyer = "Nordic Wear AB", poNumber = "PO-1", currency = "EUR", lcNumber = lcNo,
            lines = new[] { new { description = "Tee", quantity = 2000, unitPrice = 5.5 } } });
        Assert.Contains("currency_mismatch", Codes(inv1, "warnings"));
        Assert.Contains("over_lc_value", Codes(inv1, "warnings"));
        await Approve(inv1, review: true);
        var inv2 = await Create("commercial.invoice", new { invoiceNo = $"INV-{Guid.NewGuid():N}"[..14], invoiceDate = Iso(today), buyer = "Nordic Wear AB", poNumber = "PO-1", currency = "USD", lcNumber = lcNo,
            lines = new[] { new { description = "Tee", quantity = 10, unitPrice = 5 } } });

        // A shipment after the latest shipment date, and a second invoice where partial shipment is forbidden.
        var ship = await Create("commercial.shipment", new { invoiceNo = inv1No, packingListNo = "PL-1", mode = "SEA", blNumber = $"BL-{Guid.NewGuid():N}"[..12], etd = Iso(today.AddDays(-1)) });
        Assert.Contains("late_shipment", Codes(ship, "warnings"));
        Assert.Contains("partial_shipment_not_allowed", Codes(ship, "warnings"));

        // Back-to-back LCs above 75 % of the master LC.
        var btb = await Create("commercial.btb_lc", new { btbLcNumber = $"BTB-{Guid.NewGuid():N}"[..13], masterLcNumber = lcNo, openingDate = Iso(today), supplier = "ABC Textiles",
            bank = "City Bank", currency = "USD", value = 8000 });
        Assert.Contains("btb_over_limit", Codes(btb, "warnings"));
        await Approve(btb);

        // Bank submission: the bank's discrepancies and a short realization.
        var sub = await Create("commercial.bank_submission", new { invoiceNo = inv1No, bank = "City Bank", submittedOn = Iso(today), currency = "USD", billValue = 11000,
            discrepancies = "Late shipment", realizedOn = Iso(today), realizedAmount = 9000 });
        Assert.Equal(2000m, sub.Body.GetProperty("data").GetProperty("shortfall").GetDecimal());
        Assert.Contains("bank_discrepancy", Codes(sub, "warnings"));
        Assert.Contains("short_realization", Codes(sub, "warnings"));
        await Approve(sub);

        // The LC position adds up the approved documents.
        var pos = await Send(HttpMethod.Post, "/api/documents", commercial.Token, new { factoryId = f, typeCode = "commercial.lc_position", periodFrom = Iso(today) });
        Is(HttpStatusCode.Created, pos);
        var row = pos.Body.GetProperty("data").GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("lcNumber").GetString() == lcNo);
        Assert.Equal(11000m, row.GetProperty("invoiced").GetDecimal());
        Assert.Equal(8000m, row.GetProperty("btbOpened").GetDecimal());
        Assert.Equal(80m, row.GetProperty("btbPct").GetDecimal());
        Assert.Equal(2000m, row.GetProperty("outstanding").GetDecimal());
        Assert.Equal("FULLY DRAWN", row.GetProperty("status").GetString());
        _ = inv2;
    }

    [DockerFact]
    public async Task High_risk_documents_are_verified_then_approved_by_different_people_and_rejections_need_a_reason()
    {
        var (f, _) = await NewFactory();
        var commercial = await NewPerson(R.CommercialOfficer, f);
        var controller = await NewPerson(R.DocumentController, f);
        var manager = await NewPerson(R.FactoryManager, f);
        var inv = await Send(HttpMethod.Post, "/api/documents", commercial.Token, new
        {
            factoryId = f, typeCode = "commercial.invoice", mode = "form",
            data = new { invoiceNo = $"INV-{Guid.NewGuid():N}"[..14], invoiceDate = Today, buyer = "Nordic", poNumber = "PO-X", currency = "USD",
                lines = new[] { new { description = "Tee", quantity = 100, unitPrice = 2 } } },
        });
        Is(HttpStatusCode.Created, inv);
        var id = Id(inv);
        Assert.Equal("REVIEW_AND_APPROVE", inv.Body.GetProperty("document").GetProperty("approvalLevel").GetString());
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{id}/submit", commercial.Token, new { }));

        // Notified: the reviewer (document controller), not the approver yet, never the preparer.
        await Db(async db =>
        {
            Assert.True(await db.UserNotifications.AnyAsync(n => n.UserId == controller.Id && n.EntityId == id));
            Assert.False(await db.UserNotifications.AnyAsync(n => n.UserId == commercial.Id && n.EntityId == id));
        });

        Is(HttpStatusCode.Conflict, await Send(HttpMethod.Post, $"/api/documents/{id}/approve", manager.Token, new { }), "verification_required");
        Is(HttpStatusCode.Forbidden, await Send(HttpMethod.Post, $"/api/documents/{id}/approve", controller.Token, new { }));   // controller approves nothing
        Is(HttpStatusCode.BadRequest, await Send(HttpMethod.Post, $"/api/documents/{id}/reject", controller.Token, new { }), "reason_required");
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{id}/verify", controller.Token, new { }));
        var ok = await Send(HttpMethod.Post, $"/api/documents/{id}/approve", manager.Token, new { });
        Is(HttpStatusCode.OK, ok);
        Assert.Equal("APPROVED", Status(ok));
        Assert.Contains(ok.Body.GetProperty("history").EnumerateArray(), h => h.GetProperty("action").GetString() == "verified");
        await Db(async db =>
            Assert.True(await db.AuditLog.AnyAsync(a => a.EntityId == id && a.Action == "document.approved")));
    }

    [DockerFact]
    public async Task Categories_factories_and_lines_isolate_documents()
    {
        var (f, line) = await NewFactory();
        var (other, _) = await NewFactory();
        var hr = await NewPerson(R.HrOfficer, f);
        var store = await NewPerson(R.StoreOfficer, f);
        var foreignManager = await NewPerson(R.FactoryManager, other);
        var sup = await NewPerson(R.ProductionSupervisor, f, line);
        var leave = await Send(HttpMethod.Post, "/api/documents", hr.Token, new { factoryId = f, typeCode = "hr.leave", mode = "form", data = new { leaveType = "SICK" } });
        Is(HttpStatusCode.Created, leave);
        Assert.Contains(leave.Body.GetProperty("checks").GetProperty("missing").EnumerateArray(), m => m.GetProperty("field").GetString() == "workerCode");
        Is(HttpStatusCode.NotFound, await Send(HttpMethod.Get, $"/api/documents/{Id(leave)}", store.Token));            // other category
        Is(HttpStatusCode.NotFound, await Send(HttpMethod.Get, $"/api/documents/{Id(leave)}", foreignManager.Token));   // other factory
        Is(HttpStatusCode.Forbidden, await Send(HttpMethod.Post, "/api/documents", store.Token, new { factoryId = f, typeCode = "hr.leave" }), "category_not_permitted");
        // Supervisors prepare only line documents of their own lines.
        Is(HttpStatusCode.BadRequest, await Send(HttpMethod.Post, "/api/documents", sup.Token, new { factoryId = f, typeCode = "production.daily" }), "line_required");
        var mine = await Send(HttpMethod.Post, "/api/documents", sup.Token, new { factoryId = f, typeCode = "production.line", lineId = line });
        Is(HttpStatusCode.Created, mine);
        Assert.Equal("GENERATED", mine.Body.GetProperty("document").GetProperty("source").GetString());
        Assert.Contains(mine.Body.GetProperty("checks").GetProperty("warnings").EnumerateArray(), w => w.GetProperty("code").GetString() == "no_output_recorded");
        Is(HttpStatusCode.Conflict, await Send(HttpMethod.Post, "/api/documents", sup.Token, new { factoryId = f, typeCode = "production.line", lineId = line }), "duplicate_document");
    }

    [DockerFact]
    public async Task Daily_production_report_is_generated_from_recorded_output_and_figures_cant_be_typed_over()
    {
        var (f, line) = await NewFactory();
        var manager = await NewPerson(R.FactoryManager, f);
        var admin = await NewPerson(R.FactoryAdmin, f);
        var day = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6)).AddDays(-1);
        await Db(async db =>
        {
            var style = new ProductionStyle { Id = Guid.NewGuid(), FactoryId = f, Code = $"S-{Guid.NewGuid():N}"[..10], Name = "Tee" };
            db.ProductionStyles.Add(style);
            var order = new ProductionOrder { Id = Guid.NewGuid(), OrderNumber = $"PO-{Guid.NewGuid():N}"[..12], StyleId = style.Id, Quantity = 1000, DueDate = day.AddDays(30), FactoryId = f, CreatedByEmail = "t@t" };
            db.ProductionOrders.Add(order);
            await db.SaveChangesAsync();
            var start = day.ToDateTime(new TimeOnly(3, 0), DateTimeKind.Utc);
            db.ProductionOutputEvents.Add(new ProductionOutputEvent { LineId = line, OrderId = order.Id, Stage = ProductionStage.SewingOutput, IntervalStartUtc = start, IntervalEndUtc = start.AddHours(1),
                ProductionDate = day, Quantity = 120, ReworkQuantity = 4, RejectQuantity = 1, OperatorsPresent = 20, Source = ProductionDataSource.Manual, RecordedByEmail = "t@t" });
            db.ProductionOutputEvents.Add(new ProductionOutputEvent { LineId = line, OrderId = order.Id, Stage = ProductionStage.Cutting, IntervalStartUtc = start, IntervalEndUtc = start.AddHours(1),
                ProductionDate = day, Quantity = 300, DowntimeMinutes = 15, DowntimeReason = "Power cut", Source = ProductionDataSource.Manual, RecordedByEmail = "t@t" });
            await db.SaveChangesAsync();
        });
        var r = await Send(HttpMethod.Post, "/api/documents", admin.Token, new { factoryId = f, typeCode = "production.daily", periodFrom = day.ToString("yyyy-MM-dd") });
        Is(HttpStatusCode.Created, r);
        var data = r.Body.GetProperty("data");
        Assert.Equal(120, data.GetProperty("sewingOutput").GetInt32());
        Assert.Equal(300, data.GetProperty("cutting").GetInt32());
        Assert.Equal(4, data.GetProperty("rework").GetInt32());
        Assert.Equal(15m, data.GetProperty("downtimeMinutes").GetDecimal());

        // A person can only add remarks: typed figures are ignored.
        var saved = await Send(HttpMethod.Put, $"/api/documents/{Id(r)}", admin.Token, new { data = new { sewingOutput = 999, remarks = "Power cut at 9:00" } });
        Is(HttpStatusCode.OK, saved);
        Assert.Equal(120, saved.Body.GetProperty("data").GetProperty("sewingOutput").GetInt32());
        Assert.Equal("Power cut at 9:00", saved.Body.GetProperty("data").GetProperty("remarks").GetString());
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(r)}/submit", admin.Token, new { }));
        Is(HttpStatusCode.Forbidden, await Send(HttpMethod.Post, $"/api/documents/{Id(r)}/approve", admin.Token, new { }), "own_document");
        Is(HttpStatusCode.OK, await Send(HttpMethod.Post, $"/api/documents/{Id(r)}/approve", manager.Token, new { }));
        using var client = Api.RawClient();
        using var pdfReq = new HttpRequestMessage(HttpMethod.Get, $"/api/documents/{Id(r)}/export?format=pdf");
        pdfReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", manager.Token);
        pdfReq.Headers.Add(TestClientIpStartupFilter.Header, TestClientIpStartupFilter.NewAddress());
        var pdf = await client.SendAsync(pdfReq);
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("%PDF", Encoding.ASCII.GetString((await pdf.Content.ReadAsByteArrayAsync())[..4]));
    }
}
