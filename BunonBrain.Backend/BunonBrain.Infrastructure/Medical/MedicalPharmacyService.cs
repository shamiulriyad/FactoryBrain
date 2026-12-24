using BunonBrain.Application.History;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Application.Medical;
using BunonBrain.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using static BunonBrain.Infrastructure.Medical.MedicalCore;

namespace BunonBrain.Infrastructure.Medical;

/// <summary>
/// Medicine catalogue, batch stock and dispensing. Every quantity change writes
/// an append-only stock transaction with the batch balance after it, inside the
/// same database transaction as the change; batches are row-locked so two
/// dispensers can't hand out the same tablets. Dispensing is FEFO (first
/// expiry, first out) and never uses an expired batch.
/// </summary>
public sealed class MedicalPharmacyService : IMedicalPharmacyService
{
    private readonly MedicalCore _m;
    private readonly MedicalCareService _care;
    private Persistence.BunonBrainDbContext Db => _m.Db;

    public MedicalPharmacyService(MedicalCore core, MedicalCareService care) { _m = core; _care = care; }

    // ── Catalogue ──────────────────────────────────────────────────────────

    private async Task<List<MedMedicineDto>> MedicineDtosAsync(IQueryable<Medicine> q, CancellationToken ct)
    {
        var today = Today;
        var rows = await q.Select(m => new
        {
            M = m,
            OnHand = Db.MedicineBatches.Where(b => b.MedicineId == m.Id && b.ExpiryDate >= today).Sum(b => (decimal?)b.QuantityOnHand) ?? 0,
            Nearest = Db.MedicineBatches.Where(b => b.MedicineId == m.Id && b.ExpiryDate >= today && b.QuantityOnHand > 0).Min(b => (DateOnly?)b.ExpiryDate),
            Batches = Db.MedicineBatches.Count(b => b.MedicineId == m.Id && b.QuantityOnHand > 0),
        }).ToListAsync(ct);
        return rows.Select(r => ToDto(r.M, r.OnHand, r.Nearest, r.Batches)).ToList();
    }

    private static MedMedicineDto ToDto(Medicine m, decimal onHand, DateOnly? nearest, int batches) =>
        new(m.Id, m.FactoryId, m.Code, m.GenericName, m.BrandName, m.Strength, m.Form, m.Category, m.Unit, m.MinimumStock, m.IsActive, m.Notes,
            onHand, nearest, m.IsActive && onHand < m.MinimumStock, batches, m.Version);

    public async Task<AccessResult<IReadOnlyList<MedMedicineDto>>> MedicinesAsync(AccessContext caller, Guid? factoryId, string? q, string? category, bool includeInactive, CancellationToken ct)
    {
        if (FactoryOutOfScope(caller, factoryId)) return NoFactory<IReadOnlyList<MedMedicineDto>>();
        var query = InScope(Db.Medicines.AsNoTracking(), caller, factoryId);
        if (!includeInactive) query = query.Where(m => m.IsActive);
        if (Clean(category) is { } cat) query = query.Where(m => m.Category == cat);
        if (Clean(q) is { } text)
        {
            var like = $"%{text.Replace("%", "").Replace("_", "")}%";
            query = query.Where(m => EF.Functions.ILike(m.GenericName, like) || EF.Functions.ILike(m.Code, like) || (m.BrandName != null && EF.Functions.ILike(m.BrandName, like)));
        }
        var list = await MedicineDtosAsync(query.OrderBy(m => m.GenericName).ThenBy(m => m.Strength).Take(500), ct);
        return AccessResult<IReadOnlyList<MedMedicineDto>>.Ok(list);
    }

    public async Task<AccessResult<MedMedicineDto>> SaveMedicineAsync(AccessContext caller, Guid? id, MedMedicineWrite b, string? traceId, CancellationToken ct)
    {
        Medicine m;
        if (id is { } mid)
        {
            var found = await Db.Medicines.FirstOrDefaultAsync(x => x.Id == mid, ct);
            if (found is null || !caller.CanAccessFactory(found.FactoryId)) return NotFound<MedMedicineDto>("medicine");
            if (b.ExpectedVersion is { } v && v != found.Version) return Stale<MedMedicineDto>();
            m = found;
        }
        else
        {
            if (await _m.TargetFactoryAsync(caller, b.FactoryId, ct) is not { } f) return NoFactory<MedMedicineDto>();
            m = new Medicine { FactoryId = f };
        }
        if (MedicalRules.Norm(b.Code) is { } code)
        {
            if (code.Length > 32 || !code.All(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_'))
                return AccessResult<MedMedicineDto>.Invalid("invalid_code", "The code is up to 32 letters, digits, '-' or '_'.");
            m.Code = code;
        }
        if (Clean(b.GenericName) is { } g) m.GenericName = Clip(g, 160)!;
        if (Clean(b.Category) is { } cat) m.Category = Clip(cat, 60)!;
        if (Clean(b.Unit) is { } unit) m.Unit = Clip(unit.ToLowerInvariant(), 24)!;
        if (id is null && (m.Code is null || m.GenericName is null || m.Category is null || m.Unit is null))
            return AccessResult<MedMedicineDto>.Invalid("fields_required", "Code, generic name, category and unit are required.");
        if (MedicalRules.Norm(b.Form) is { } form)
        {
            if (!MedicalRules.Is(form, MedicalRules.MedicineForms)) return AccessResult<MedMedicineDto>.Invalid("invalid_form", "Choose the dosage form from the list.");
            m.Form = form;
        }
        if (b.MinimumStock is { } min)
        {
            if (min < 0 || min > 1_000_000) return AccessResult<MedMedicineDto>.Invalid("invalid_minimum", "The minimum stock must be 0 or more.");
            m.MinimumStock = min;
        }
        if (b.BrandName is not null) m.BrandName = Clip(Clean(b.BrandName), 160);
        if (b.Strength is not null) m.Strength = Clip(Clean(b.Strength), 60);
        if (b.Notes is not null) m.Notes = Clip(Clean(b.Notes), 500);
        if (b.IsActive is { } active) m.IsActive = active;
        m.UpdatedAt = DateTimeOffset.UtcNow;
        if (id is null) Db.Medicines.Add(m);
        _m.Audit(caller, m.FactoryId, id is null ? "medicine.created" : "medicine.updated", "medicine", m.Id, null, null, m.IsActive ? "active" : "inactive", m.Code, traceId);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale<MedMedicineDto>(); }
        catch (DbUpdateException ex) when (IsUnique(ex)) { return AccessResult<MedMedicineDto>.Conflict("duplicate_code", $"The code {m.Code} is already used in this factory."); }
        var dto = (await MedicineDtosAsync(Db.Medicines.AsNoTracking().Where(x => x.Id == m.Id), ct))[0];
        return id is null ? AccessResult<MedMedicineDto>.Created(dto) : AccessResult<MedMedicineDto>.Ok(dto);
    }

    // ── Batches & stock ────────────────────────────────────────────────────

    private static MedBatchDto ToDto(MedicineBatch b, Medicine m, DateOnly today) =>
        new(b.Id, b.MedicineId, m.Code, m.GenericName + (m.Strength is null ? "" : " " + m.Strength), b.BatchNumber, b.ExpiryDate, b.Supplier, b.UnitCost,
            b.ReceivedQuantity, b.QuantityOnHand, b.ReceivedOn, b.ReceivedByEmail, b.ExpiryDate.DayNumber - today.DayNumber);

    private async Task<List<MedBatchDto>> BatchDtosAsync(IQueryable<MedicineBatch> q, CancellationToken ct)
    {
        var today = Today;
        var rows = await (from b in q join m in Db.Medicines.AsNoTracking() on b.MedicineId equals m.Id select new { B = b, M = m }).ToListAsync(ct);
        return rows.Select(r => ToDto(r.B, r.M, today)).ToList();
    }

    public async Task<AccessResult<IReadOnlyList<MedBatchDto>>> BatchesAsync(AccessContext caller, Guid? factoryId, Guid? medicineId, bool withStockOnly, CancellationToken ct)
    {
        if (FactoryOutOfScope(caller, factoryId)) return NoFactory<IReadOnlyList<MedBatchDto>>();
        var q = InScope(Db.MedicineBatches.AsNoTracking(), caller, factoryId);
        if (medicineId is { } mid) q = q.Where(b => b.MedicineId == mid);
        if (withStockOnly) q = q.Where(b => b.QuantityOnHand > 0);
        var list = await BatchDtosAsync(q.OrderBy(b => b.ExpiryDate).ThenBy(b => b.BatchNumber).Take(1000), ct);
        return AccessResult<IReadOnlyList<MedBatchDto>>.Ok(list);
    }

    private void Ledger(AccessContext caller, MedicineBatch b, string kind, decimal signed, string? reason, Guid? dispensationId = null) =>
        Db.MedicalStockTransactions.Add(new MedicalStockTransaction
        {
            FactoryId = b.FactoryId, MedicineId = b.MedicineId, BatchId = b.Id, Kind = kind, Quantity = signed, BatchBalanceAfter = b.QuantityOnHand,
            Reason = Clip(reason, 500), DispensationId = dispensationId, ActorUserId = caller.UserId, ActorEmail = caller.Email,
        });

    private static Task LockBatchesAsync(Persistence.BunonBrainDbContext db, Guid[] medicineIds, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM med_medicine_batches WHERE \"MedicineId\" = ANY({medicineIds}) FOR UPDATE", ct);

    public async Task<AccessResult<MedBatchDto>> ReceiveAsync(AccessContext caller, MedReceiveStock b, string? traceId, CancellationToken ct)
    {
        var med = b.MedicineId is { } id ? await Db.Medicines.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) : null;
        if (med is null || !caller.CanAccessFactory(med.FactoryId)) return AccessResult<MedBatchDto>.Invalid("medicine_not_found", "Choose a medicine from the catalogue.");
        if (!med.IsActive) return AccessResult<MedBatchDto>.Conflict("medicine_inactive", "This medicine is inactive. Reactivate it before receiving stock.");
        if (MedicalRules.Norm(b.BatchNumber) is not { } batchNo || batchNo.Length > 60) return AccessResult<MedBatchDto>.Invalid("batch_required", "Give the batch number printed on the pack.");
        if (b.ExpiryDate is not { } expiry) return AccessResult<MedBatchDto>.Invalid("expiry_required", "Give the expiry date printed on the pack.");
        if (expiry <= Today) return AccessResult<MedBatchDto>.Invalid("expired", "This batch is already expired; don't receive it into stock.");
        if (b.Quantity is not { } qty || qty <= 0 || qty > 10_000_000) return AccessResult<MedBatchDto>.Invalid("invalid_quantity", "The quantity must be more than 0.");
        if (b.UnitCost is { } cost && cost < 0) return AccessResult<MedBatchDto>.Invalid("invalid_cost", "The unit cost can't be negative.");
        var receivedOn = b.ReceivedOn ?? Today;
        if (receivedOn > Today) return AccessResult<MedBatchDto>.Invalid("in_future", "The received date can't be in the future.");

        var strategy = Db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            Db.ChangeTracker.Clear();
            await using var tx = await Db.Database.BeginTransactionAsync(ct);
            await LockBatchesAsync(Db, new[] { med.Id }, ct);
            var batch = await Db.MedicineBatches.FirstOrDefaultAsync(x => x.MedicineId == med.Id && x.BatchNumber == batchNo, ct);
            if (batch is not null && batch.ExpiryDate != expiry)
            {
                await tx.RollbackAsync(ct);
                return AccessResult<MedBatchDto>.Conflict("batch_expiry_mismatch", $"Batch {batchNo} is already recorded with expiry {batch.ExpiryDate:yyyy-MM-dd}. Check the pack.");
            }
            if (batch is null)
            {
                batch = new MedicineBatch
                {
                    FactoryId = med.FactoryId, MedicineId = med.Id, BatchNumber = batchNo, ExpiryDate = expiry, Supplier = Clip(Clean(b.Supplier), 160), UnitCost = b.UnitCost,
                    ReceivedOn = receivedOn, ReceivedByEmail = caller.Email,
                };
                Db.MedicineBatches.Add(batch);
            }
            batch.ReceivedQuantity += qty;
            batch.QuantityOnHand += qty;
            Ledger(caller, batch, "RECEIPT", qty, Clean(b.Supplier) is { } s ? $"From {s}" : null);
            _m.Audit(caller, med.FactoryId, "stock.received", "medicine_batch", batch.Id, null, null, null, $"{med.Code} {batchNo} +{qty:0.##}", traceId);
            await Db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return AccessResult<MedBatchDto>.Created(ToDto(batch, med, Today));
        });
    }

    public async Task<AccessResult<MedBatchDto>> AdjustAsync(AccessContext caller, MedAdjustStock b, string? traceId, CancellationToken ct)
    {
        var probe = b.BatchId is { } bid ? await Db.MedicineBatches.AsNoTracking().FirstOrDefaultAsync(x => x.Id == bid, ct) : null;
        if (probe is null || !caller.CanAccessFactory(probe.FactoryId)) return NotFound<MedBatchDto>("batch");
        var kind = MedicalRules.Norm(b.Kind);
        if (!MedicalRules.Is(kind, MedicalRules.AdjustKinds)) return AccessResult<MedBatchDto>.Invalid("invalid_kind", "Choose: stock found (in), stock lost or damaged (out), or expired write-off.");
        if (Clean(b.Reason) is not { } reason) return AccessResult<MedBatchDto>.Invalid("reason_required", "Every stock adjustment needs a reason (it is kept in the ledger).");
        if (kind != "EXPIRED_WRITE_OFF" && (b.Quantity is not { } q0 || q0 <= 0)) return AccessResult<MedBatchDto>.Invalid("invalid_quantity", "The quantity must be more than 0.");
        if (kind == "EXPIRED_WRITE_OFF" && probe.ExpiryDate >= Today) return AccessResult<MedBatchDto>.Conflict("not_expired", "Only an expired batch is written off as expired. Use 'stock out' for damage or loss.");
        var med = await Db.Medicines.AsNoTracking().FirstAsync(x => x.Id == probe.MedicineId, ct);

        var strategy = Db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            Db.ChangeTracker.Clear();
            await using var tx = await Db.Database.BeginTransactionAsync(ct);
            await LockBatchesAsync(Db, new[] { probe.MedicineId }, ct);
            var batch = await Db.MedicineBatches.FirstAsync(x => x.Id == probe.Id, ct);
            var qty = kind == "EXPIRED_WRITE_OFF" ? b.Quantity ?? batch.QuantityOnHand : b.Quantity!.Value;
            if (qty <= 0)
            {
                await tx.RollbackAsync(ct);
                return AccessResult<MedBatchDto>.Conflict("nothing_on_hand", "Nothing is on hand in this batch.");
            }
            var signed = kind == "ADJUST_IN" ? qty : -qty;
            if (batch.QuantityOnHand + signed < 0)
            {
                await tx.RollbackAsync(ct);
                return AccessResult<MedBatchDto>.Conflict("insufficient_stock", $"Only {batch.QuantityOnHand:0.##} {med.Unit} on hand in batch {batch.BatchNumber}.");
            }
            batch.QuantityOnHand += signed;
            Ledger(caller, batch, kind!, signed, reason);
            _m.Audit(caller, batch.FactoryId, "stock.adjusted", "medicine_batch", batch.Id, null, null, kind, $"{med.Code} {batch.BatchNumber} {signed:+0.##;-0.##}", traceId);
            await Db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return AccessResult<MedBatchDto>.Ok(ToDto(batch, med, Today));
        });
    }

    public async Task<AccessResult<MedPage<MedStockTransactionDto>>> TransactionsAsync(AccessContext caller, Guid? factoryId, Guid? medicineId, string? kind, int page, int pageSize, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        if (FactoryOutOfScope(caller, factoryId)) return NoFactory<MedPage<MedStockTransactionDto>>();
        var (p, size) = Paging(page, pageSize);
        var q = InScope(Db.MedicalStockTransactions.AsNoTracking(), caller, factoryId);
        if (medicineId is { } mid) q = q.Where(t => t.MedicineId == mid);
        if (MedicalRules.Norm(kind) is { } k) q = q.Where(t => t.Kind == k);
        var days = HistoryWindow.Of(from, to);
        if (days.From is { } since) q = q.Where(x => x.At >= since);
        if (days.Before is { } before) q = q.Where(x => x.At < before);
        var total = await q.CountAsync(ct);
        var rows = await (from t in q.OrderByDescending(t => t.At).ThenByDescending(t => t.Id).Skip((p - 1) * size).Take(size)
                          join m in Db.Medicines.AsNoTracking() on t.MedicineId equals m.Id
                          join b in Db.MedicineBatches.AsNoTracking() on t.BatchId equals b.Id
                          select new
                          {
                              T = t, m.Code, m.GenericName, m.Strength, b.BatchNumber,
                              Rx = (from d in Db.MedicineDispensations where d.Id == t.DispensationId
                                    join x in Db.Prescriptions on d.PrescriptionId equals x.Id select x.Reference).FirstOrDefault(),
                          }).ToListAsync(ct);
        var items = rows.OrderByDescending(r => r.T.At).ThenByDescending(r => r.T.Id).Select(r => new MedStockTransactionDto(r.T.Id, r.T.At, r.T.MedicineId, r.Code,
            r.GenericName + (r.Strength is null ? "" : " " + r.Strength), r.BatchNumber, r.T.Kind, r.T.Quantity, r.T.BatchBalanceAfter, r.T.Reason, r.Rx, r.T.ActorEmail)).ToList();
        return AccessResult<MedPage<MedStockTransactionDto>>.Ok(new MedPage<MedStockTransactionDto>(items, p, size, total));
    }

    public async Task<AccessResult<MedStockAlerts>> AlertsAsync(AccessContext caller, Guid? factoryId, CancellationToken ct)
    {
        if (await _m.ViewFactoryAsync(caller, factoryId, ct) is not { } f) return NoFactory<MedStockAlerts>();
        var settings = await _m.SettingsOrDefaultAsync(f, ct);
        var today = Today;
        var horizon = today.AddDays(settings.ExpiryAlertDays);
        var meds = await MedicineDtosAsync(Db.Medicines.AsNoTracking().Where(m => m.FactoryId == f && m.IsActive), ct);
        var low = meds.Where(m => m.LowStock).OrderBy(m => m.MinimumStock == 0 ? 1 : m.OnHand / m.MinimumStock).ThenBy(m => m.GenericName).ToList();
        var batches = Db.MedicineBatches.AsNoTracking().Where(b => b.FactoryId == f && b.QuantityOnHand > 0);
        var expiring = await BatchDtosAsync(batches.Where(b => b.ExpiryDate >= today && b.ExpiryDate <= horizon).OrderBy(b => b.ExpiryDate), ct);
        var expired = await BatchDtosAsync(batches.Where(b => b.ExpiryDate < today).OrderBy(b => b.ExpiryDate), ct);
        return AccessResult<MedStockAlerts>.Ok(new MedStockAlerts(low, expiring, expired, settings.ExpiryAlertDays));
    }

    // ── Dispensing ─────────────────────────────────────────────────────────

    public async Task<AccessResult<IReadOnlyList<MedPrescriptionDetail>>> DispensingQueueAsync(AccessContext caller, Guid? factoryId, CancellationToken ct)
    {
        if (FactoryOutOfScope(caller, factoryId)) return NoFactory<IReadOnlyList<MedPrescriptionDetail>>();
        var list = await InScope(Db.Prescriptions.AsNoTracking(), caller, factoryId).Include(p => p.Items)
            .Where(p => p.Status == "FINALIZED" || p.Status == "PARTIALLY_DISPENSED")
            .OrderBy(p => p.FinalizedAt).Take(40).ToListAsync(ct);
        var result = new List<MedPrescriptionDetail>(list.Count);
        foreach (var x in list) result.Add(await _care.PrescriptionDetailAsync(caller, x, ct));
        return AccessResult<IReadOnlyList<MedPrescriptionDetail>>.Ok(result);
    }

    public async Task<AccessResult<MedPrescriptionDetail>> DispenseAsync(AccessContext caller, Guid prescriptionId, MedDispenseRequest b, string? traceId, CancellationToken ct)
    {
        var probe = await Db.Prescriptions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == prescriptionId, ct);
        if (probe is null || !caller.CanAccessFactory(probe.FactoryId) || probe.Status == "DRAFT") return NotFound<MedPrescriptionDetail>("prescription");
        if (b.Lines is null || b.Lines.Count == 0 || b.Lines.All(l => l.Quantity <= 0))
            return AccessResult<MedPrescriptionDetail>.Invalid("lines_required", "Enter the quantity handed out for at least one medicine.");
        if (b.Lines.Any(l => l.Quantity < 0)) return AccessResult<MedPrescriptionDetail>.Invalid("invalid_quantity", "Quantities can't be negative.");
        if (b.Lines.GroupBy(l => l.ItemId).Any(g => g.Count() > 1)) return AccessResult<MedPrescriptionDetail>.Invalid("duplicate_line", "Each medicine appears once.");
        var lowStock = new List<(Guid MedicineId, string Name)>();

        var strategy = Db.Database.CreateExecutionStrategy();
        var outcome = await strategy.ExecuteAsync(async () =>
        {
            Db.ChangeTracker.Clear();
            lowStock.Clear();
            await using var tx = await Db.Database.BeginTransactionAsync(ct);
            await Db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM med_prescriptions WHERE \"Id\" = {prescriptionId} FOR UPDATE", ct);
            var x = await Db.Prescriptions.Include(p => p.Items).FirstAsync(p => p.Id == prescriptionId, ct);

            async Task<AccessResult<Prescription>> Refuse(AccessResult<Prescription> r) { await tx.RollbackAsync(ct); return r; }

            if (!MedicalRules.CanDispense(x.Status))
                return await Refuse(AccessResult<Prescription>.Conflict("not_dispensable", $"The prescription is {x.Status.ToLowerInvariant().Replace('_', ' ')}; nothing to dispense."));
            if (b.ExpectedVersion is { } v && v != x.Version) return await Refuse(Stale<Prescription>());

            var lines = b.Lines.Where(l => l.Quantity > 0).ToList();
            var items = new List<(PrescriptionItem Item, decimal Qty)>();
            foreach (var l in lines)
            {
                var item = x.Items.FirstOrDefault(i => i.Id == l.ItemId);
                if (item is null) return await Refuse(AccessResult<Prescription>.Invalid("item_not_found", "A line doesn't belong to this prescription."));
                if (item.MedicineId is null)
                    return await Refuse(AccessResult<Prescription>.Invalid("not_in_catalogue", $"{item.MedicineName} isn't kept in the medical store; the worker gets it outside."));
                var remaining = item.Quantity - item.DispensedQuantity;
                if (l.Quantity > remaining)
                    return await Refuse(AccessResult<Prescription>.Invalid("over_dispense", $"{item.MedicineName}: only {remaining:0.##} left to dispense on this prescription."));
                items.Add((item, l.Quantity));
            }

            var medIds = items.Select(i => i.Item.MedicineId!.Value).Distinct().ToArray();
            await LockBatchesAsync(Db, medIds, ct);
            var today = Today;
            var batches = await Db.MedicineBatches.Where(bt => medIds.Contains(bt.MedicineId) && bt.FactoryId == x.FactoryId && bt.ExpiryDate >= today && bt.QuantityOnHand > 0)
                .OrderBy(bt => bt.ExpiryDate).ThenBy(bt => bt.ReceivedOn).ToListAsync(ct);
            var meds = await Db.Medicines.AsNoTracking().Where(m => medIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, ct);

            foreach (var (item, qty) in items)
            {
                var mid = item.MedicineId!.Value;
                var available = batches.Where(bt => bt.MedicineId == mid).ToList();
                var have = available.Sum(bt => bt.QuantityOnHand);
                if (have < qty)
                    return await Refuse(AccessResult<Prescription>.Conflict("insufficient_stock",
                        $"{item.MedicineName}: only {have:0.##} {meds[mid].Unit} in unexpired stock. Dispense less (the rest stays pending) or receive stock first."));
                var left = qty;
                foreach (var bt in available)
                {
                    if (left <= 0) break;
                    var take = Math.Min(left, bt.QuantityOnHand);
                    bt.QuantityOnHand -= take;
                    left -= take;
                    var d = new MedicineDispensation
                    {
                        FactoryId = x.FactoryId, PrescriptionId = x.Id, PrescriptionItemId = item.Id, WorkerId = x.WorkerId, MedicineId = mid, BatchId = bt.Id, Quantity = take,
                        DispensedByUserId = caller.UserId, DispensedByEmail = caller.Email, Note = Clip(Clean(b.Note), 500),
                    };
                    Db.MedicineDispensations.Add(d);
                    Ledger(caller, bt, "DISPENSE", -take, x.Reference, d.Id);
                }
                item.DispensedQuantity += qty;
                var after = batches.Where(bt => bt.MedicineId == mid).Sum(bt => bt.QuantityOnHand);
                if (meds[mid].IsActive && after < meds[mid].MinimumStock) lowStock.Add((mid, meds[mid].GenericName));
            }

            var from = x.Status;
            x.Status = MedicalRules.AfterDispense(x.Items.Select(i => (i.Quantity, i.DispensedQuantity, i.MedicineId is not null)));
            x.UpdatedAt = DateTimeOffset.UtcNow;
            _m.Audit(caller, x.FactoryId, "prescription.dispensed", "prescription", x.Id, x.WorkerId, from, x.Status, $"{x.Reference} · {items.Count} line(s)", traceId);
            foreach (var (mid, name) in lowStock)
                await _m.NotifyHoldersAsync(x.FactoryId, Permissions.MedicalPharmacyManage, "medical.stock", "Medicine running low",
                    $"{name} is below its minimum stock.", "/app/medical/pharmacy?tab=alerts", "medicine", mid, null, ct, $"low:{mid}:{Today:yyyyMMdd}");
            try
            {
                await Db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (IsCheck(ex))
            {
                return await Refuse(AccessResult<Prescription>.Conflict("insufficient_stock", "Stock changed while dispensing. Reload and try again."));
            }
            await tx.CommitAsync(ct);
            return AccessResult<Prescription>.Ok(x);
        });
        if (outcome.Value is not { } done) return new AccessResult<MedPrescriptionDetail>(outcome.Outcome, default, outcome.Code, outcome.Message);
        return AccessResult<MedPrescriptionDetail>.Ok(await _care.PrescriptionDetailAsync(caller, done, ct));
    }

    public async Task<AccessResult<MedPage<MedDispensationDto>>> DispensationsAsync(AccessContext caller, Guid? factoryId, DateOnly? from, DateOnly? to, int page, int pageSize, CancellationToken ct)
    {
        if (FactoryOutOfScope(caller, factoryId)) return NoFactory<MedPage<MedDispensationDto>>();
        var (p, size) = Paging(page, pageSize);
        var q = InScope(Db.MedicineDispensations.AsNoTracking(), caller, factoryId);
        if (from is { } f) { var start = DayStart(f); q = q.Where(d => d.DispensedAt >= start); }
        if (to is { } t) { var end = DayStart(t.AddDays(1)); q = q.Where(d => d.DispensedAt < end); }
        var total = await q.CountAsync(ct);
        var items = await MedicalQueries.DispensationsAsync(_m, q.OrderByDescending(d => d.DispensedAt).Skip((p - 1) * size).Take(size), true, ct);
        return AccessResult<MedPage<MedDispensationDto>>.Ok(new MedPage<MedDispensationDto>(items.OrderByDescending(d => d.DispensedAt).ToList(), p, size, total));
    }
}
