using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace PuJiang.V1.Persistence;

internal sealed class ExpansionState
{
    public Guid GenealogyId { get; set; }
    public Guid LineageId { get; set; }
    public string ViewMode { get; set; } = "";
    public Guid PlacementId { get; set; }
    public bool Collapsed { get; set; }
}

internal sealed class ExpansionReceipt
{
    public Guid OperationId { get; set; }
    public Guid GenealogyId { get; set; }
    public Guid LineageId { get; set; }
    public string ViewMode { get; set; } = "";
    public string Payload { get; set; } = "";
}

internal sealed class ExpansionVersion
{
    public Guid GenealogyId { get; set; }
    public Guid LineageId { get; set; }
    public string ViewMode { get; set; } = "";
    public long Revision { get; set; }
}

public sealed record ExpansionChange(Guid PlacementId, bool Collapsed);
public sealed record ExpansionCommand(Guid OperationId, Guid GenealogyId, Guid LineageId, string ViewMode, IReadOnlyList<ExpansionChange> Changes, long ExpectedRevision = 0);
public sealed record ExpansionSnapshot(long Revision, HashSet<Guid> Collapsed);

// This store can only open databases created by the isolated-test capability.
public sealed class IsolatedExpansionStore(IsolatedTestDatabase database)
{
    internal Func<Task>? AfterCommitForTest { get; set; }
    internal Func<Task>? BeforeReceiptForTest { get; set; }
    private static string Payload(ExpansionCommand command) => JsonSerializer.Serialize(new { command.ExpectedRevision, Changes = command.Changes.OrderBy(x => x.PlacementId) });

    public async Task<bool> IsSupportedAsync()
    {
        await using var db = database.OpenContext();
        var count = await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS Value FROM sqlite_master WHERE type = 'table' AND name IN ('ExpansionStates', 'ExpansionReceipts', 'ExpansionVersions')").SingleAsync();
        if (count != 0 && count != 3) throw new InvalidDataException("展开状态结构不完整，已保留原始样本。");
        return count == 3;
    }

    public async Task<HashSet<Guid>> ReadCollapsedAsync(Guid genealogy, Guid lineage, string viewMode)
        => (await ReadAsync(genealogy, lineage, viewMode)).Collapsed;

    // Only a marker written when a new lineage is created opts into the new default.
    // Existing lineages with no saved version retain their former all-open state.
    public async Task<Guid?> InitializeNewLineageAsync(Guid genealogy, Guid lineage, string viewMode)
    {
        await using var db = database.OpenContext();
        await using var tx = await db.Database.BeginTransactionAsync();
        if (!await db.Lineages.AnyAsync(x => x.Id == lineage && x.GenealogyId == genealogy)) throw new InvalidOperationException("谱系已失效。");
        var version = await db.ExpansionVersions.SingleOrDefaultAsync(x => x.GenealogyId == genealogy && x.LineageId == lineage && x.ViewMode == viewMode);
        if (version is null || version.Revision != 0) return null;
        var roots = await db.Placements.Where(x => x.LineageId == lineage && x.ParentPlacementId == null).Select(x => x.Id).Take(2).ToListAsync();
        if (roots.Count != 1) return null; // no root yet, or ambiguous legacy structure
        var changed = await db.ExpansionVersions.Where(x => x.GenealogyId == genealogy && x.LineageId == lineage && x.ViewMode == viewMode && x.Revision == 0)
            .ExecuteUpdateAsync(x => x.SetProperty(v => v.Revision, 1));
        if (changed != 1) throw new InvalidOperationException("展开状态已变化，请重新读取。");
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO ExpansionStates (GenealogyId, LineageId, ViewMode, PlacementId, Collapsed) SELECT {genealogy}, {lineage}, {viewMode}, Id, 1 FROM Placements WHERE LineageId = {lineage} AND ParentPlacementId IS NOT NULL");
        await tx.CommitAsync();
        return roots[0];
    }

    public async Task<ExpansionSnapshot> ReadAsync(Guid genealogy, Guid lineage, string viewMode)
    {
        await using var db = database.OpenContext();
        await using var tx = await db.Database.BeginTransactionAsync();
        if (!await db.Lineages.AnyAsync(x => x.Id == lineage && x.GenealogyId == genealogy)) throw new InvalidOperationException("谱系已失效。");
        var revision = await db.ExpansionVersions.Where(x => x.GenealogyId == genealogy && x.LineageId == lineage && x.ViewMode == viewMode).Select(x => (long?)x.Revision).SingleOrDefaultAsync() ?? 0;
        var values = await db.ExpansionStates.Where(x => x.GenealogyId == genealogy && x.LineageId == lineage && x.ViewMode == viewMode && x.Collapsed)
            .Select(x => x.PlacementId).ToListAsync();
        await tx.CommitAsync();
        return new ExpansionSnapshot(revision, values.ToHashSet());
    }

    public async Task<bool> HasReceiptAsync(ExpansionCommand command)
    {
        if (BeforeReceiptForTest is not null) await BeforeReceiptForTest();
        await using var db = database.OpenContext();
        var receipt = await db.ExpansionReceipts.AsNoTracking().SingleOrDefaultAsync(x => x.OperationId == command.OperationId);
        if (receipt is null) return false;
        if (receipt.GenealogyId != command.GenealogyId || receipt.LineageId != command.LineageId || receipt.ViewMode != command.ViewMode || receipt.Payload != Payload(command))
            throw new InvalidOperationException("展开操作身份不匹配。");
        return true;
    }

    public async Task SaveAsync(ExpansionCommand command)
    {
        if (command.OperationId == Guid.Empty || command.ExpectedRevision < 0 || command.ExpectedRevision == long.MaxValue || string.IsNullOrWhiteSpace(command.ViewMode) || command.Changes.Count == 0 || command.Changes.Select(x => x.PlacementId).Distinct().Count() != command.Changes.Count)
            throw new ArgumentException("展开状态操作无效。");
        await using var db = database.OpenContext();
        await using var tx = await db.Database.BeginTransactionAsync();
        var receipt = await db.ExpansionReceipts.SingleOrDefaultAsync(x => x.OperationId == command.OperationId);
        if (receipt is not null)
        {
            if (receipt.GenealogyId != command.GenealogyId || receipt.LineageId != command.LineageId || receipt.ViewMode != command.ViewMode || receipt.Payload != Payload(command)) throw new InvalidOperationException("展开操作身份不匹配。");
            return;
        }
        if (!await db.Lineages.AnyAsync(x => x.Id == command.LineageId && x.GenealogyId == command.GenealogyId)) throw new InvalidOperationException("谱系已失效。");
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT OR IGNORE INTO ExpansionVersions (GenealogyId, LineageId, ViewMode, Revision) VALUES ({command.GenealogyId}, {command.LineageId}, {command.ViewMode}, 0)");
        var changed = await db.ExpansionVersions.Where(x => x.GenealogyId == command.GenealogyId && x.LineageId == command.LineageId && x.ViewMode == command.ViewMode && x.Revision == command.ExpectedRevision)
            .ExecuteUpdateAsync(x => x.SetProperty(v => v.Revision, v => v.Revision + 1));
        if (changed != 1) throw new InvalidOperationException("展开状态已变化，请重新读取。");
        var ids = command.Changes.Select(x => x.PlacementId).ToArray();
        if (await db.Placements.CountAsync(x => x.LineageId == command.LineageId && ids.Contains(x.Id)) != ids.Length) throw new InvalidOperationException("位置已失效。");
        foreach (var change in command.Changes)
        {
            var state = await db.ExpansionStates.SingleOrDefaultAsync(x => x.GenealogyId == command.GenealogyId && x.LineageId == command.LineageId && x.ViewMode == command.ViewMode && x.PlacementId == change.PlacementId);
            if (state is null) db.ExpansionStates.Add(new() { GenealogyId = command.GenealogyId, LineageId = command.LineageId, ViewMode = command.ViewMode, PlacementId = change.PlacementId, Collapsed = change.Collapsed });
            else state.Collapsed = change.Collapsed;
        }
        db.ExpansionReceipts.Add(new() { OperationId = command.OperationId, GenealogyId = command.GenealogyId, LineageId = command.LineageId, ViewMode = command.ViewMode, Payload = Payload(command) });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        if (AfterCommitForTest is not null) await AfterCommitForTest();
    }
}
