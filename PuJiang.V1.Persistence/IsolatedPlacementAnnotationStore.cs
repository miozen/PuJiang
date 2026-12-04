using Microsoft.EntityFrameworkCore;
using PuJiang.Domain;
namespace PuJiang.V1.Persistence;
internal sealed class PlacementAnnotationRow { public Guid PlacementId { get; set; } public Guid RelationContext { get; set; } public string Key { get; set; }=""; public string Value { get; set; }=""; public long Revision { get; set; } }
internal sealed class PlacementAnnotationReceipt { public Guid OperationId { get; set; } public Guid GenealogyId { get; set; } public Guid LineageId { get; set; } public Guid PersonId { get; set; } public Guid PlacementId { get; set; } public Guid RelationContext { get; set; } public string Key { get; set; }=""; public string Value { get; set; }=""; public long ExpectedRevision { get; set; } }
public sealed record PlacementAnnotation(string Key,string Value,long Revision);
public sealed record UpdatePlacementAnnotation(Guid OperationId,Guid GenealogyId,Guid LineageId,Guid PersonId,Guid PlacementId,string Key,string Value,long ExpectedRevision,Guid? ExpectedParentPlacementId=null,Guid? ExpectedRelationId=null);
public sealed class IsolatedPlacementAnnotationStore(IsolatedTestDatabase database)
{
    public static readonly IReadOnlySet<string> Keys=new HashSet<string>(StringComparer.Ordinal) { "child_label", "branch_text", "heading_text" };
    public static readonly IReadOnlySet<string> ChildLabels=new HashSet<string>(StringComparer.Ordinal) { "", "生子", "嗣子", "祧子", "继子", "养子", "义子", "抚子", "螟蛉子", "随母子", "赘子", "契子", "假子", "外子", "异性子", "抱子", "拾子", "寄子" };
    private static async Task<Placement> Verify(V1Context c,Guid g,Guid l,Guid p,Guid place,string? key,CancellationToken ct)
    {
        if(!await c.Lineages.AnyAsync(x=>x.Id==l && x.GenealogyId==g,ct)) throw new InvalidOperationException("谱系不存在。");
        var node=await c.Placements.AsNoTracking().SingleOrDefaultAsync(x=>x.LineageId==l && x.Id==place && x.PersonId==p,ct) ?? throw new InvalidOperationException("人物位置已失效。");
        if(key=="child_label" && node.ParentPlacementId is null) throw new InvalidOperationException("当前位置没有父位置，不能记录父子称谓。");
        return node;
    }
    private static async Task<Guid?> RelationId(V1Context c,Guid lineage,Placement node,CancellationToken ct)
    {
        if(node.ParentPlacementId is not Guid parentId)return null;
        var parent=await c.Placements.AsNoTracking().SingleOrDefaultAsync(x=>x.LineageId==lineage&&x.Id==parentId,ct) ?? throw new InvalidOperationException("父位置不存在。");
        var heir=await c.Successions.AsNoTracking().SingleOrDefaultAsync(x=>x.LineageId==lineage&&x.HeirPlacementId==node.Id,ct);
        if(heir is not null){if(heir.ChildId!=node.PersonId||heir.HeirFatherId!=parent.PersonId||heir.HeirFatherPlacementId!=parentId)throw new InvalidOperationException("嗣继关系与位置不一致。");return heir.Id;}
        var tiao=await c.TiaoSuccessions.AsNoTracking().SingleOrDefaultAsync(x=>x.LineageId==lineage&&x.TiaoPlacementId==node.Id,ct);
        if(tiao is not null){if(tiao.ChildId!=node.PersonId||tiao.FatherId!=parent.PersonId||tiao.FatherPlacementId!=parentId)throw new InvalidOperationException("祧继关系与位置不一致。");return tiao.Id;}
        return await c.BiologicalParents.AsNoTracking().Where(x=>x.LineageId==lineage&&x.ChildId==node.PersonId&&x.ParentId==parent.PersonId&&x.Role==ParentRole.Father).Select(x=>(Guid?)x.Id).SingleOrDefaultAsync(ct);
    }
    public async Task<IReadOnlyList<PlacementAnnotation>> ReadAsync(Guid g,Guid l,Guid p,Guid place,CancellationToken ct=default)
    {
        await using var c=database.OpenContext();await using var tx=await c.Database.BeginTransactionAsync(ct);var node=await Verify(c,g,l,p,place,null,ct);
        var relation=await RelationId(c,l,node,ct);
        var rows=await c.Set<PlacementAnnotationRow>().AsNoTracking().Where(x=>x.PlacementId==place && (x.Key=="child_label" ? x.RelationContext==(relation??Guid.Empty) : x.RelationContext==Guid.Empty)).ToListAsync(ct);
        if(rows.Any(x=>!Keys.Contains(x.Key)||x.Revision<1||x.Value is null||x.Key=="child_label"&&!ChildLabels.Contains(x.Value))) throw new InvalidOperationException("谱载资料异常，请核实。");
        await tx.CommitAsync(ct);return rows.Select(x=>new PlacementAnnotation(x.Key,x.Value,x.Revision)).ToArray();
    }
    public async Task SaveAsync(UpdatePlacementAnnotation x,CancellationToken ct=default)
    {
        ArgumentNullException.ThrowIfNull(x);
        if(x.OperationId==Guid.Empty||x.GenealogyId==Guid.Empty||x.LineageId==Guid.Empty||x.PersonId==Guid.Empty||x.PlacementId==Guid.Empty||x.Key is null||!Keys.Contains(x.Key)||x.Value is null||x.Key=="child_label"&&!ChildLabels.Contains(x.Value)||x.ExpectedRevision<0||x.ExpectedRevision==long.MaxValue)throw new ArgumentException("谱载资料无效。");
        await using var c=database.OpenContext();await using var tx=await c.Database.BeginTransactionAsync(ct);
        var receipt=await c.Set<PlacementAnnotationReceipt>().SingleOrDefaultAsync(z=>z.OperationId==x.OperationId,ct);
        if(receipt is not null){if(receipt.GenealogyId!=x.GenealogyId||receipt.LineageId!=x.LineageId||receipt.PersonId!=x.PersonId||receipt.PlacementId!=x.PlacementId||receipt.Key!=x.Key||receipt.Value!=x.Value||receipt.ExpectedRevision!=x.ExpectedRevision||receipt.RelationContext!=(x.ExpectedRelationId??Guid.Empty))throw new InvalidOperationException("操作身份已用于不同资料。");return;}
        var node=await Verify(c,x.GenealogyId,x.LineageId,x.PersonId,x.PlacementId,x.Key,ct);
        if(x.Key=="child_label" && (x.ExpectedParentPlacementId is null || node.ParentPlacementId!=x.ExpectedParentPlacementId))throw new InvalidOperationException("父子位置已变化，请重新读取。");
        var relation=await RelationId(c,x.LineageId,node,ct);
        if(x.Key=="child_label" && (x.ExpectedRelationId is null || relation!=x.ExpectedRelationId))throw new InvalidOperationException("父子关系已变化，请重新读取。");
        if(x.Key!="child_label" && (x.ExpectedParentPlacementId is not null || x.ExpectedRelationId is not null))throw new ArgumentException("谱载位置上下文无效。");
        var parentContext=x.ExpectedRelationId??Guid.Empty;
        var row=await c.Set<PlacementAnnotationRow>().SingleOrDefaultAsync(z=>z.PlacementId==x.PlacementId&&z.Key==x.Key&&z.RelationContext==parentContext,ct);
        if((row?.Revision??0)!=x.ExpectedRevision)throw new InvalidOperationException("谱载资料已变化，请重新读取。");
        if(row is null){row=new(){PlacementId=x.PlacementId,RelationContext=parentContext,Key=x.Key};c.Add(row);}row.Value=x.Value;row.Revision=x.ExpectedRevision+1;
        c.Add(new PlacementAnnotationReceipt { OperationId=x.OperationId,GenealogyId=x.GenealogyId,LineageId=x.LineageId,PersonId=x.PersonId,PlacementId=x.PlacementId,RelationContext=parentContext,Key=x.Key,Value=x.Value,ExpectedRevision=x.ExpectedRevision });await c.SaveChangesAsync(ct);await tx.CommitAsync(ct);
    }
    public async Task<bool> HasReceiptAsync(Guid id,CancellationToken ct=default){await using var c=database.OpenContext();return await c.Set<PlacementAnnotationReceipt>().AsNoTracking().AnyAsync(x=>x.OperationId==id,ct);}
}
