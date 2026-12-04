using Microsoft.EntityFrameworkCore;
using PuJiang.Domain;
using PuJiang.V1.Application;

namespace PuJiang.V1.Persistence;

internal sealed class PersonArchiveEntry
{
    public Guid LineageId { get; set; }
    public Guid PersonId { get; set; }
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public long Revision { get; set; }
}
internal sealed class PersonArchiveReceipt
{
    public Guid OperationId { get; set; }
    public Guid GenealogyId { get; set; }
    public Guid LineageId { get; set; }
    public Guid PersonId { get; set; }
    public Guid PlacementId { get; set; }
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public long ExpectedRevision { get; set; }
}
public sealed class IsolatedPersonArchiveStore(IsolatedTestDatabase database) : IPersonArchiveStore
{
    private const string AliasesMergedMarker = "__legacy_aliases_merged";
    private static readonly string[] LegacyAliasKeys = ["courtesy_name", "art_name", "taboo_name", "posthumous_name", "childhood_name"];
    public async Task UpdateAliasesAsync(UpdatePersonAliases c, CancellationToken ct)
    {
        if (c.OperationId == Guid.Empty || c.GenealogyId == Guid.Empty || c.LineageId == Guid.Empty || c.PersonId == Guid.Empty || c.PlacementId == Guid.Empty || c.Value is null || c.ExpectedRevision < 0 || c.ExpectedRevision == long.MaxValue || c.LegacyRevisions is null || c.LegacyRevisions.Count != LegacyAliasKeys.Length || LegacyAliasKeys.Any(x => !c.LegacyRevisions.TryGetValue(x, out var rev) || rev < 0)) throw new ArgumentException("别名或目标身份无效。");
        var payload = System.Text.Json.JsonSerializer.Serialize(c);
        await using var db=database.OpenContext();await using var tx=await db.Database.BeginTransactionAsync(ct);
        var receipt=await db.PersonArchiveReceipts.SingleOrDefaultAsync(x=>x.OperationId==c.OperationId,ct);
        if(receipt is not null){if(receipt.Key!="__aliases" || receipt.Value!=payload)throw new InvalidOperationException("操作身份已用于不同输入。");return;}
        await Verify(db,c.GenealogyId,c.LineageId,c.PersonId,c.PlacementId,ct);
        var rows=await db.PersonArchiveEntries.Where(x=>x.LineageId==c.LineageId && x.PersonId==c.PersonId && (x.Key=="other_aliases" || x.Key==AliasesMergedMarker || LegacyAliasKeys.Contains(x.Key))).ToListAsync(ct);
        var merged=rows.Any(x=>x.Key==AliasesMergedMarker);if(merged!=c.ExpectedMerged)throw new InvalidOperationException("别名资料已变化，请重新读取。");
        foreach(var key in LegacyAliasKeys)if((rows.SingleOrDefault(x=>x.Key==key)?.Revision??0)!=c.LegacyRevisions[key])throw new InvalidOperationException("旧别名资料已变化，请重新读取。");
        var row=rows.SingleOrDefault(x=>x.Key=="other_aliases");if((row?.Revision??0)!=c.ExpectedRevision)throw new InvalidOperationException("别名资料已变化，请重新读取。");
        if(row is null)db.PersonArchiveEntries.Add(new(){LineageId=c.LineageId,PersonId=c.PersonId,Key="other_aliases",Value=c.Value,Revision=1});else{row.Value=c.Value;row.Revision++;}
        if(!merged)db.PersonArchiveEntries.Add(new(){LineageId=c.LineageId,PersonId=c.PersonId,Key=AliasesMergedMarker,Value="1",Revision=1});
        db.PersonArchiveReceipts.Add(new(){OperationId=c.OperationId,GenealogyId=c.GenealogyId,LineageId=c.LineageId,PersonId=c.PersonId,PlacementId=c.PlacementId,Key="__aliases",Value=payload});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
    }
    public async Task UpdateNameAsync(UpdatePersonName c, CancellationToken ct)
    {
        if (c.OperationId == Guid.Empty || c.GenealogyId == Guid.Empty || c.LineageId == Guid.Empty || c.PersonId == Guid.Empty || c.PlacementId == Guid.Empty || c.Surname is null || c.GenealogyName is null || c.ExpectedName is null || string.IsNullOrWhiteSpace(c.Surname + c.GenealogyName) || c.SurnameRevision < 0 || c.GenealogyNameRevision < 0) throw new ArgumentException("姓名或目标身份无效。");
        var payload = System.Text.Json.JsonSerializer.Serialize(c);
        await using var db = database.OpenContext(); await using var tx = await db.Database.BeginTransactionAsync(ct);
        var receipt = await db.PersonArchiveReceipts.SingleOrDefaultAsync(x => x.OperationId == c.OperationId, ct);
        if (receipt is not null) { if (receipt.Key != "__name" || receipt.Value != payload) throw new InvalidOperationException("操作身份已用于不同输入。"); return; }
        await Verify(db, c.GenealogyId, c.LineageId, c.PersonId, c.PlacementId, ct);
        var person = await db.People.SingleAsync(x => x.LineageId == c.LineageId && x.Id == c.PersonId, ct);
        if (person.Name != c.ExpectedName) throw new InvalidOperationException("人物姓名已变化，请重新读取。");
        foreach (var (key, value, expected) in new[] { ("recorded_surname", c.Surname, c.SurnameRevision), ("genealogy_name", c.GenealogyName, c.GenealogyNameRevision) })
        {
            var row = await db.PersonArchiveEntries.SingleOrDefaultAsync(x => x.LineageId == c.LineageId && x.PersonId == c.PersonId && x.Key == key, ct);
            if ((row?.Revision ?? 0) != expected || expected == long.MaxValue) throw new InvalidOperationException("姓名资料已变化，请重新读取。");
            if (row is null) db.PersonArchiveEntries.Add(new() { LineageId = c.LineageId, PersonId = c.PersonId, Key = key, Value = value, Revision = 1 });
            else { row.Value = value; row.Revision++; }
        }
        person.UpdateProfile(c.Surname + c.GenealogyName, person.Sex);
        db.PersonArchiveReceipts.Add(new() { OperationId = c.OperationId, GenealogyId = c.GenealogyId, LineageId = c.LineageId, PersonId = c.PersonId, PlacementId = c.PlacementId, Key = "__name", Value = payload });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }
    private static async Task Verify(V1Context db, Guid g, Guid l, Guid person, Guid placement, CancellationToken ct)
    {
        if (!await db.Lineages.AnyAsync(x => x.Id == l && x.GenealogyId == g, ct) || !await db.People.AnyAsync(x => x.LineageId == l && x.Id == person, ct))
            throw new InvalidOperationException("人物或谱系不存在。");
        var place = await db.Placements.AsNoTracking().SingleOrDefaultAsync(x => x.LineageId == l && x.Id == placement, ct) ?? throw new InvalidOperationException("人物位置已失效。");
        if (place.PersonId != person && !await db.SpouseUnions.AnyAsync(x => x.LineageId == l && x.FatherId == place.PersonId && x.SpouseId == person, ct))
            throw new InvalidOperationException("人物与当前位置无明确配偶关系。");
    }
    public async Task<IReadOnlyList<PersonArchiveField>> ReadAsync(Guid g, Guid l, Guid person, Guid placement, CancellationToken ct)
    {
        await using var db = database.OpenContext(); await using var tx = await db.Database.BeginTransactionAsync(ct);
        await Verify(db, g, l, person, placement, ct);
        var rows = await db.PersonArchiveEntries.AsNoTracking().Where(x => x.LineageId == l && x.PersonId == person && !x.Key.StartsWith("visibility:")).ToListAsync(ct);
        if (rows.Any(x => x.Key != AliasesMergedMarker && !PersonArchiveFields.IsAllowed(x.Key) || x.Revision < 1 || !PersonArchiveFields.IsValidValue(x.Key, x.Value))) throw new InvalidOperationException("人物档案资料异常，请核实。");
        var merged = rows.Any(x => x.Key == AliasesMergedMarker);
        await tx.CommitAsync(ct); return rows.Where(x => x.Key != AliasesMergedMarker).Select(x => new PersonArchiveField(x.Key, x.Value, x.Revision, x.Key == "other_aliases" && merged)).ToArray();
    }
    public async Task<bool> HasReceiptAsync(Guid id, CancellationToken ct) { await using var db = database.OpenContext(); return await db.PersonArchiveReceipts.AsNoTracking().AnyAsync(x => x.OperationId == id, ct); }
    public async Task UpdateAsync(UpdatePersonArchiveField c, CancellationToken ct)
    {
        if (c.OperationId == Guid.Empty || c.GenealogyId == Guid.Empty || c.LineageId == Guid.Empty || c.PersonId == Guid.Empty || c.PlacementId == Guid.Empty || !PersonArchiveFields.IsAllowed(c.Key) || PersonArchiveFields.IsNameField(c.Key) || !PersonArchiveFields.IsValidValue(c.Key, c.Value) || c.ExpectedRevision < 0) throw new ArgumentException("人物档案内容或身份无效。");
        await using var db = database.OpenContext(); await using var tx = await db.Database.BeginTransactionAsync(ct);
        var receipt = await db.PersonArchiveReceipts.SingleOrDefaultAsync(x => x.OperationId == c.OperationId, ct);
        if (receipt is not null)
        {
            if (receipt.GenealogyId != c.GenealogyId || receipt.LineageId != c.LineageId || receipt.PersonId != c.PersonId || receipt.PlacementId != c.PlacementId || receipt.Key != c.Key || receipt.Value != c.Value || receipt.ExpectedRevision != c.ExpectedRevision) throw new InvalidOperationException("操作身份已用于不同输入。");
            return;
        }
        await Verify(db, c.GenealogyId, c.LineageId, c.PersonId, c.PlacementId, ct);
        if (c.Key is "courtesy_name" or "art_name" or "taboo_name" or "posthumous_name" or "childhood_name" && await db.PersonArchiveEntries.AnyAsync(x => x.LineageId == c.LineageId && x.PersonId == c.PersonId && x.Key == AliasesMergedMarker, ct)) throw new InvalidOperationException("别名已合并，请通过别名字段修改。");
        var row = await db.PersonArchiveEntries.SingleOrDefaultAsync(x => x.LineageId == c.LineageId && x.PersonId == c.PersonId && x.Key == c.Key, ct);
        if ((row?.Revision ?? 0) != c.ExpectedRevision) throw new InvalidOperationException("该项资料已变化，请重新读取。");
        if (c.ExpectedRevision == long.MaxValue) throw new InvalidOperationException("档案版本不可用。");
        if (row is null) db.PersonArchiveEntries.Add(new() { LineageId = c.LineageId, PersonId = c.PersonId, Key = c.Key, Value = c.Value, Revision = 1 });
        else { row.Value = c.Value; row.Revision++; }
        if (c.Key == "other_aliases" && await db.PersonArchiveEntries.AnyAsync(x => x.LineageId == c.LineageId && x.PersonId == c.PersonId && LegacyAliasKeys.Contains(x.Key), ct) && !await db.PersonArchiveEntries.AnyAsync(x => x.LineageId == c.LineageId && x.PersonId == c.PersonId && x.Key == AliasesMergedMarker, ct)) throw new InvalidOperationException("已有分项别名，请使用合并别名操作。");
        db.PersonArchiveReceipts.Add(new() { OperationId = c.OperationId, GenealogyId = c.GenealogyId, LineageId = c.LineageId, PersonId = c.PersonId, PlacementId = c.PlacementId, Key = c.Key, Value = c.Value, ExpectedRevision = c.ExpectedRevision });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }
}
