using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace PuJiang.V1.Persistence;

internal sealed class ViewportState
{
    public Guid GenealogyId { get; set; }
    public Guid LineageId { get; set; }
    public string ViewMode { get; set; } = "";
    public long Revision { get; set; }
    public double Scale { get; set; }
    public double Horizontal { get; set; }
    public double Vertical { get; set; }
}

internal sealed class ViewportReceipt
{
    public Guid OperationId { get; set; }
    public Guid GenealogyId { get; set; }
    public Guid LineageId { get; set; }
    public string ViewMode { get; set; } = "";
    public string Payload { get; set; } = "";
}

public sealed record ViewportSnapshot(long Revision, double Scale, double Horizontal, double Vertical);
public sealed record ViewportCommand(Guid OperationId, Guid GenealogyId, Guid LineageId, string ViewMode, long ExpectedRevision, double Scale, double Horizontal, double Vertical);

// Scoped exclusively to newly created isolated samples; no migrations or production paths.
public sealed class IsolatedViewportStore(IsolatedTestDatabase database)
{
    internal Func<Task>? AfterCommitForTest { get; set; }
    internal Func<Task>? BeforeReceiptForTest { get; set; }
    private static string Payload(ViewportCommand command) => JsonSerializer.Serialize(new { command.ExpectedRevision, command.Scale, command.Horizontal, command.Vertical });
    private static bool Valid(double scale, double x, double y) => double.IsFinite(scale) && scale >= 0.4 && scale <= 2.5 && double.IsFinite(x) && x >= 0 && double.IsFinite(y) && y >= 0;

    public async Task<bool> IsSupportedAsync()
    {
        await using var db = database.OpenContext();
        var count = await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS Value FROM sqlite_master WHERE type = 'table' AND name IN ('ViewportStates', 'ViewportReceipts')").SingleAsync();
        if (count != 0 && count != 2) throw new InvalidDataException("视口配置结构不完整，原样本已保留。");
        return count == 2;
    }

    public async Task<ViewportSnapshot?> ReadAsync(Guid genealogy, Guid lineage, string viewMode)
    {
        await using var db = database.OpenContext();
        if (!await db.Lineages.AnyAsync(x => x.Id == lineage && x.GenealogyId == genealogy)) throw new InvalidOperationException("谱系已失效。");
        var state = await db.ViewportStates.AsNoTracking().SingleOrDefaultAsync(x => x.GenealogyId == genealogy && x.LineageId == lineage && x.ViewMode == viewMode);
        if (state is null) return null;
        if (state.Revision <= 0 || !Valid(state.Scale, state.Horizontal, state.Vertical)) throw new InvalidDataException("视口配置损坏，原配置已保留。");
        return new(state.Revision, state.Scale, state.Horizontal, state.Vertical);
    }

    public async Task<bool> HasReceiptAsync(ViewportCommand command)
    {
        if (BeforeReceiptForTest is not null) await BeforeReceiptForTest();
        await using var db = database.OpenContext();
        var receipt = await db.ViewportReceipts.AsNoTracking().SingleOrDefaultAsync(x => x.OperationId == command.OperationId);
        if (receipt is null) return false;
        if (receipt.GenealogyId != command.GenealogyId || receipt.LineageId != command.LineageId || receipt.ViewMode != command.ViewMode || receipt.Payload != Payload(command)) throw new InvalidOperationException("视口操作身份不匹配。");
        return true;
    }

    public async Task SaveAsync(ViewportCommand command)
    {
        if (command.OperationId == Guid.Empty || command.ExpectedRevision < 0 || command.ExpectedRevision == long.MaxValue || string.IsNullOrWhiteSpace(command.ViewMode) || !Valid(command.Scale, command.Horizontal, command.Vertical)) throw new ArgumentException("视口状态无效。");
        await using var db = database.OpenContext();
        await using var tx = await db.Database.BeginTransactionAsync();
        var receipt = await db.ViewportReceipts.SingleOrDefaultAsync(x => x.OperationId == command.OperationId);
        if (receipt is not null)
        {
            if (receipt.GenealogyId != command.GenealogyId || receipt.LineageId != command.LineageId || receipt.ViewMode != command.ViewMode || receipt.Payload != Payload(command)) throw new InvalidOperationException("视口操作身份不匹配。");
            return;
        }
        if (!await db.Lineages.AnyAsync(x => x.Id == command.LineageId && x.GenealogyId == command.GenealogyId)) throw new InvalidOperationException("谱系已失效。");
        var existing = await db.ViewportStates.SingleOrDefaultAsync(x => x.GenealogyId == command.GenealogyId && x.LineageId == command.LineageId && x.ViewMode == command.ViewMode);
        if (existing is not null && (existing.Revision <= 0 || !Valid(existing.Scale, existing.Horizontal, existing.Vertical))) throw new InvalidDataException("视口配置损坏，原配置已保留。");
        if (existing is null)
        {
            if (command.ExpectedRevision != 0) throw new InvalidOperationException("视口状态已变化，请重新读取。");
            db.ViewportStates.Add(new() { GenealogyId = command.GenealogyId, LineageId = command.LineageId, ViewMode = command.ViewMode, Revision = 1, Scale = command.Scale, Horizontal = command.Horizontal, Vertical = command.Vertical });
        }
        else
        {
            var changed = await db.ViewportStates.Where(x => x.GenealogyId == command.GenealogyId && x.LineageId == command.LineageId && x.ViewMode == command.ViewMode && x.Revision == command.ExpectedRevision)
                .ExecuteUpdateAsync(x => x.SetProperty(v => v.Revision, v => v.Revision + 1).SetProperty(v => v.Scale, command.Scale).SetProperty(v => v.Horizontal, command.Horizontal).SetProperty(v => v.Vertical, command.Vertical));
            if (changed != 1) throw new InvalidOperationException("视口状态已变化，请重新读取。");
        }
        db.ViewportReceipts.Add(new() { OperationId = command.OperationId, GenealogyId = command.GenealogyId, LineageId = command.LineageId, ViewMode = command.ViewMode, Payload = Payload(command) });
        await db.SaveChangesAsync(); await tx.CommitAsync();
        if (AfterCommitForTest is not null) await AfterCommitForTest();
    }
}
