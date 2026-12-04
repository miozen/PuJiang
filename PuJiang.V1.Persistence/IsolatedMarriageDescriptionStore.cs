using Microsoft.EntityFrameworkCore;
namespace PuJiang.V1.Persistence;

internal sealed class MarriageDescriptionRow
{
    public Guid UnionId { get; set; }
    public string Title { get; set; } = "";
    public string Prefix { get; set; } = "";
    public string Note { get; set; } = "";
    public long Revision { get; set; }
}
internal sealed class MarriageDescriptionReceipt
{
    public Guid OperationId { get; set; }
    public Guid UnionId { get; set; }
    public string Title { get; set; } = "";
    public string Prefix { get; set; } = "";
    public string Note { get; set; } = "";
    public long ExpectedRevision { get; set; }
}
public sealed record MarriageDescription(string Title, string Prefix, string Note, long Revision);
public sealed class IsolatedMarriageDescriptionStore(IsolatedTestDatabase database)
{
    private static async Task Verify(V1Context c, Guid g, Guid l, Guid owner, Guid place, Guid spouse, Guid union, CancellationToken ct)
    {
        if (!await c.Lineages.AnyAsync(x=>x.Id==l && x.GenealogyId==g,ct) || !await c.Placements.AnyAsync(x=>x.Id==place && x.LineageId==l && x.PersonId==owner,ct) || !await c.SpouseUnions.AnyAsync(x=>x.Id==union && x.LineageId==l && x.FatherId==owner && x.SpouseId==spouse,ct)) throw new InvalidOperationException("婚配关系或人物位置已失效。");
    }
    public async Task<MarriageDescription> ReadAsync(Guid g, Guid l, Guid owner, Guid place, Guid spouse, Guid union, CancellationToken ct=default)
    {
        await using var c=database.OpenContext(); await using var tx=await c.Database.BeginTransactionAsync(ct); await Verify(c,g,l,owner,place,spouse,union,ct);
        var row=await c.Set<MarriageDescriptionRow>().AsNoTracking().SingleOrDefaultAsync(x=>x.UnionId==union,ct); await tx.CommitAsync(ct);
        return row is null ? new("","","",0) : new(row.Title,row.Prefix,row.Note,row.Revision);
    }
    public async Task SaveAsync(Guid operation, Guid g, Guid l, Guid owner, Guid place, Guid spouse, Guid union, MarriageDescription value, CancellationToken ct=default)
    {
        if(operation==Guid.Empty || value.Revision<0 || value.Revision==long.MaxValue || value.Title is null || value.Prefix is null || value.Note is null) throw new ArgumentException("婚配资料无效。");
        await using var c=database.OpenContext(); await using var tx=await c.Database.BeginTransactionAsync(ct);
        var old=await c.Set<MarriageDescriptionReceipt>().SingleOrDefaultAsync(x=>x.OperationId==operation,ct);
        if(old is not null) { if(old.UnionId!=union || old.Title!=value.Title || old.Prefix!=value.Prefix || old.Note!=value.Note || old.ExpectedRevision!=value.Revision) throw new InvalidOperationException("操作身份已用于不同资料。"); return; }
        await Verify(c,g,l,owner,place,spouse,union,ct);
        var row=await c.Set<MarriageDescriptionRow>().SingleOrDefaultAsync(x=>x.UnionId==union,ct);
        if((row?.Revision??0)!=value.Revision) throw new InvalidOperationException("婚配资料已变化，请重新读取。");
        if(row is null) { row=new() { UnionId=union }; c.Add(row); }
        row.Title=value.Title; row.Prefix=value.Prefix; row.Note=value.Note; row.Revision=value.Revision+1;
        c.Add(new MarriageDescriptionReceipt { OperationId=operation, UnionId=union, Title=value.Title, Prefix=value.Prefix, Note=value.Note, ExpectedRevision=value.Revision });
        await c.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }
    public async Task<bool> HasReceiptAsync(Guid operation, CancellationToken ct=default) { await using var c=database.OpenContext(); return await c.Set<MarriageDescriptionReceipt>().AsNoTracking().AnyAsync(x=>x.OperationId==operation,ct); }
}
