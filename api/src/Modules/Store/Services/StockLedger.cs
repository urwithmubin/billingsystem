using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Store.Domain;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Persistence;

namespace Platform.Modules.Store.Services;

/// <summary>Where a quantity sits: one material in one store, optionally at a location and in a batch.</summary>
public readonly record struct StockKey(Guid MaterialId, Guid WarehouseId, Guid? LocationId, string? BatchNo);

/// <summary>Source document fields copied onto every movement it creates.</summary>
public sealed record MovementSource(string DocumentType, Guid DocumentId, string? DocumentNo, DateOnly Date, Guid? ProjectId, Guid? VendorId);

/// <summary>
/// Applies signed quantities to stock balances and writes the immutable ledger, valuing stock at moving
/// weighted-average cost (PRD sections 14 and 34). Must run inside a transaction: <see cref="LockAsync"/>
/// takes transaction-scoped locks per material and store so concurrent postings cannot oversell.
/// </summary>
public sealed class StockLedger(PlatformDbContext db)
{
    private readonly Dictionary<StockKey, StockBalance> balances = [];
    private readonly Dictionary<Guid, Warehouse> warehouses = [];
    private readonly Dictionary<Guid, string> materialCodes = [];

    /// <summary>Locks every material/store pair in a fixed order, so two postings never wait on each other in a cycle.</summary>
    public async Task LockAsync(IEnumerable<StockKey> keys, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Stock postings must run inside a transaction.");
        }

        foreach (var lockKey in keys.Select(k => LockId(k.MaterialId, k.WarehouseId)).Distinct().Order())
        {
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({lockKey})", ct);
        }
    }

    /// <summary>Current balance for a key, read after locking. Returns zero quantity when there is none yet.</summary>
    public async Task<StockBalance> BalanceAsync(StockKey key, CancellationToken ct)
    {
        if (balances.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var balance = await db.Set<StockBalance>().SingleOrDefaultAsync(b =>
            b.MaterialId == key.MaterialId && b.WarehouseId == key.WarehouseId &&
            b.LocationId == key.LocationId && b.BatchNo == key.BatchNo, ct);
        if (balance is null)
        {
            balance = new StockBalance { MaterialId = key.MaterialId, WarehouseId = key.WarehouseId, LocationId = key.LocationId, BatchNo = key.BatchNo };
            db.Add(balance);
        }

        balances[key] = balance;
        return balance;
    }

    /// <summary>
    /// Moves <paramref name="quantity"/> (base unit, signed) in or out. Stock coming in needs a unit cost.
    /// Stock going out leaves at the current average cost unless <paramref name="unitCost"/> is given
    /// (used by reversals so the ledger nets to zero).
    /// </summary>
    public async Task<StockMovement> MoveAsync(StockKey key, decimal quantity, decimal? unitCost, MovementType type, MovementSource source, Guid? brandId, CancellationToken ct)
    {
        if (quantity == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Quantity cannot be zero.");
        }

        var balance = await BalanceAsync(key, ct);
        var cost = quantity > 0
            ? unitCost ?? throw new BusinessRuleException("A unit cost is required for stock coming in.", "unitCost")
            : unitCost ?? balance.AverageCost;

        var newQuantity = balance.Quantity + quantity;
        if (quantity < 0 && newQuantity < 0 && !await AllowsNegativeAsync(key.WarehouseId, ct))
        {
            var warehouse = warehouses[key.WarehouseId];
            var place = warehouse.Code + (key.LocationId is { } loc ? $" / {await db.Set<StoreLocation>().Where(l => l.Id == loc).Select(l => l.Code).SingleAsync(ct)}" : "");
            var inStore = await db.Set<StockBalance>().Where(b => b.MaterialId == key.MaterialId && b.WarehouseId == key.WarehouseId).SumAsync(b => b.Quantity, ct);
            throw new BusinessRuleException(
                $"Not enough stock of {await MaterialCodeAsync(key.MaterialId, ct)} in {place}" +
                (key.BatchNo is null ? "" : $" (batch {key.BatchNo})") +
                $": available {balance.Quantity:0.######}, needed {-quantity:0.######}." +
                (inStore > balance.Quantity ? $" The store holds {inStore:0.######} in other locations or batches; pick the one to take it from." : ""),
                "lines");
        }

        var movementValue = Math.Round(quantity * cost, 2, MidpointRounding.AwayFromZero);
        if (newQuantity > 0)
        {
            var newValue = balance.Quantity > 0 ? balance.Quantity * balance.AverageCost + quantity * cost : newQuantity * cost;
            balance.AverageCost = Math.Round(Math.Max(newValue, 0) / newQuantity, 4, MidpointRounding.AwayFromZero);
        }
        else if (newQuantity == 0)
        {
            // Keep the last cost so a later issue on negative-allowed stores still has a value.
            balance.AverageCost = balance.AverageCost == 0 ? cost : balance.AverageCost;
        }

        balance.Quantity = newQuantity;
        balance.Value = Math.Round(newQuantity * balance.AverageCost, 2, MidpointRounding.AwayFromZero);

        var movement = new StockMovement
        {
            MovementType = type,
            MovementDate = source.Date,
            MaterialId = key.MaterialId,
            WarehouseId = key.WarehouseId,
            LocationId = key.LocationId,
            BatchNo = key.BatchNo,
            BrandId = brandId,
            Quantity = quantity,
            UnitCost = cost,
            Value = movementValue,
            ProjectId = source.ProjectId,
            VendorId = source.VendorId,
            SourceDocumentType = source.DocumentType,
            SourceDocumentId = source.DocumentId,
            SourceDocumentNo = source.DocumentNo,
            BalanceAfter = newQuantity,
        };
        db.Add(movement);
        return movement;
    }

    private async Task<bool> AllowsNegativeAsync(Guid warehouseId, CancellationToken ct)
    {
        if (!warehouses.TryGetValue(warehouseId, out var warehouse))
        {
            warehouse = await db.Set<Warehouse>().AsNoTracking().SingleAsync(w => w.Id == warehouseId, ct);
            warehouses[warehouseId] = warehouse;
        }

        return warehouse.AllowNegativeStock;
    }

    private async Task<string> MaterialCodeAsync(Guid materialId, CancellationToken ct)
    {
        if (!materialCodes.TryGetValue(materialId, out var code))
        {
            code = await db.Set<Material>().Where(m => m.Id == materialId).Select(m => m.Code).SingleAsync(ct);
            materialCodes[materialId] = code;
        }

        return code;
    }

    private static long LockId(Guid materialId, Guid warehouseId)
    {
        Span<byte> bytes = stackalloc byte[32];
        materialId.TryWriteBytes(bytes[..16]);
        warehouseId.TryWriteBytes(bytes[16..]);
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(bytes, hash);
        return BitConverter.ToInt64(hash[..8]);
    }
}
