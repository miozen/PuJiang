using Microsoft.EntityFrameworkCore;
using PuJiang.Domain;
using PuJiang.V1.Application;

namespace PuJiang.V1.Persistence;

internal sealed class ChildReceipt
{
    public Guid OperationId { get; set; }
    public Guid GenealogyId { get; set; }
    public Guid LineageId { get; set; }
    public Guid ParentPersonId { get; set; }
    public Guid ParentPlacementId { get; set; }
    public Guid? SelectedTiaoPlacementId { get; set; }
    public RootNameMode NameMode { get; set; }
    public string Name { get; set; } = "";
    public long ExpectedSpouseRevision { get; set; }
    public int? Generation { get; set; }
    public int? ExpectedParentGeneration { get; set; }
    public Guid PersonId { get; set; }
    public Guid PlacementId { get; set; }
}
internal sealed class SiblingReceipt
{
    public Guid OperationId { get; set; }
    public string Payload { get; set; } = "";
    public Guid PersonId { get; set; }
    public Guid PlacementId { get; set; }
}

// Isolated ordinary-child path; unsupported multiple-position cases fail closed.
public sealed class IsolatedChildStore(IsolatedTestDatabase database) : IChildStore
{
    public async Task<bool> HasSiblingReceiptAsync(Guid operationId, CancellationToken ct)
    {
        await using var db = database.OpenContext();
        return await db.SiblingReceipts.AsNoTracking().AnyAsync(x => x.OperationId == operationId, ct);
    }
    public async Task<ChildCreated> AddSiblingAsync(AddSibling command, CancellationToken ct)
    {
        ChildApplication.ValidateSibling(command);
        await using var db = database.OpenContext();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var payload = System.Text.Json.JsonSerializer.Serialize(command);
        var receipt = await db.SiblingReceipts.SingleOrDefaultAsync(x => x.OperationId == command.OperationId, ct);
        if (receipt is not null)
        {
            if (receipt.Payload != payload) throw new InvalidOperationException("操作身份已用于不同输入。");
            return new(receipt.PersonId, receipt.PlacementId, true);
        }
        if (!await db.Lineages.AnyAsync(x => x.Id == command.LineageId && x.GenealogyId == command.GenealogyId, ct)) throw new InvalidOperationException("目标谱系不存在。");
        var source = await db.People.SingleOrDefaultAsync(x => x.Id == command.SourcePersonId && x.LineageId == command.LineageId, ct) ?? throw new InvalidOperationException("来源人物已失效。");
        var sourcePlace = await db.Placements.SingleOrDefaultAsync(x => x.Id == command.SourcePlacementId && x.LineageId == command.LineageId && x.PersonId == source.Id, ct) ?? throw new InvalidOperationException("来源位置已失效。");
        if (sourcePlace.ParentPlacementId != command.ParentPlacementId || await db.Placements.CountAsync(x => x.LineageId == command.LineageId && x.PersonId == source.Id, ct) != 1) throw new InvalidOperationException("来源父位置已变化或多位置尚不支持。");
        var parent = await db.People.SingleOrDefaultAsync(x => x.Id == command.ParentPersonId && x.LineageId == command.LineageId, ct) ?? throw new InvalidOperationException("父人物已失效。");
        var parentPlace = await db.Placements.SingleOrDefaultAsync(x => x.Id == command.ParentPlacementId && x.LineageId == command.LineageId, ct) ?? throw new InvalidOperationException("父位置已失效。");
        OrdinaryChildRules.ValidateFather(parent, parentPlace, command.LineageId);
        if (parent.ExplicitGeneration != command.ExpectedParentGeneration) throw new InvalidOperationException("父亲世代已变化，请重新发起录入。");
        if (await db.Placements.CountAsync(x => x.LineageId == command.LineageId && x.PersonId == parent.Id, ct) != 1) throw new InvalidOperationException("多位置尚不支持。");
        if (!await db.BiologicalParents.AnyAsync(x => x.Id == command.ExpectedFatherRelationshipId && x.LineageId == command.LineageId && x.ChildId == source.Id && x.ParentId == parent.Id && x.Role == ParentRole.Father, ct)) throw new InvalidOperationException("来源生父关系已变化。");
        var sourceMother = await db.BiologicalParents.SingleOrDefaultAsync(x => x.LineageId == command.LineageId && x.ChildId == source.Id && x.Role == ParentRole.Mother, ct);
        if (sourceMother?.ParentId != command.ExpectedMotherId || source.MotherExplicitlyCleared != command.ExpectedMotherCleared || source.MotherExplicitlyCleared && sourceMother is not null) throw new InvalidOperationException("来源生母资料已变化，请重新发起操作。");
        if (sourceMother is not null && !await db.People.AnyAsync(x => x.Id == sourceMother.ParentId && x.LineageId == command.LineageId && x.Sex == PersonSex.Female, ct)) throw new InvalidOperationException("来源生母角色不一致，请先核实。");
        var siblings = await (from p in db.Placements where p.LineageId == command.LineageId && p.ParentPlacementId == parentPlace.Id join person in db.People on new { p.LineageId, Id = p.PersonId } equals new { person.LineageId, person.Id } select new { person.Sex, Placement = p }).ToListAsync(ct);
        var ordered = siblings.OrderBy(x => x.Placement.Position).ToArray();
        if (ordered.Any(x => x.Sex == PersonSex.Unknown || x.Placement.Position is null) || !ordered.Select(x => x.Placement.Position!.Value).SequenceEqual(Enumerable.Range(1, siblings.Count)) || !ordered.Select(x => x.Sex).SequenceEqual(ordered.Select(x => x.Sex).Order())) throw new InvalidOperationException("子女排序或性别尚不能安全确认，请先核实。");
        var position = ordered.Count(x => x.Sex == PersonSex.Male) + 1;
        foreach (var item in ordered.Where(x => x.Sex == PersonSex.Female)) item.Placement.SetPosition(item.Placement.Position!.Value + 1);
        var createdPerson = new Person(Guid.NewGuid(), command.LineageId, command.Name, PersonSex.Male);
        createdPerson.SetGeneration(command.Generation!.Value);
        var place = new Placement(Guid.NewGuid(), command.LineageId, createdPerson.Id, parentPlace.Id, position);
        db.People.Add(createdPerson); db.Placements.Add(place);
        db.BiologicalParents.Add(new BiologicalParent(Guid.NewGuid(), command.LineageId, createdPerson.Id, parent.Id, ParentRole.Father));
        if (sourceMother is not null) db.BiologicalParents.Add(new BiologicalParent(Guid.NewGuid(), command.LineageId, createdPerson.Id, sourceMother.ParentId, ParentRole.Mother));
        db.SiblingReceipts.Add(new SiblingReceipt { OperationId = command.OperationId, Payload = payload, PersonId = createdPerson.Id, PlacementId = place.Id });
        await ChildOrderVersions.Touch(db, command.LineageId, parentPlace.Id, ct);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return new(createdPerson.Id, place.Id, false);
    }
    public async Task<bool> HasReceiptAsync(Guid operationId, CancellationToken cancellationToken)
    {
        await using var db = database.OpenContext();
        return await db.ChildReceipts.AsNoTracking().AnyAsync(x => x.OperationId == operationId, cancellationToken);
    }
    public async Task<ChildCreated> AddAsync(AddChild command, CancellationToken cancellationToken)
    {
        ChildApplication.Validate(command);
        await using var db = database.OpenContext();
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var receipt = await db.ChildReceipts.SingleOrDefaultAsync(x => x.OperationId == command.OperationId, cancellationToken);
        if (receipt is not null)
        {
            if (receipt.GenealogyId != command.GenealogyId || receipt.LineageId != command.LineageId || receipt.ParentPersonId != command.ParentPersonId ||
                receipt.ParentPlacementId != command.ParentPlacementId || receipt.SelectedTiaoPlacementId != command.SelectedTiaoPlacementId || receipt.NameMode != command.NameMode || receipt.Name != command.Name || receipt.ExpectedSpouseRevision != command.ExpectedSpouseRevision || receipt.Generation != command.Generation || receipt.ExpectedParentGeneration != command.ExpectedParentGeneration)
                throw new InvalidOperationException("操作身份已用于不同的输入。");
            return new(receipt.PersonId, receipt.PlacementId, true);
        }
        if (!await db.Lineages.AnyAsync(x => x.Id == command.LineageId && x.GenealogyId == command.GenealogyId, cancellationToken))
            throw new InvalidOperationException("目标谱系不存在或不属于该项目。");
        var parent = await db.People.SingleOrDefaultAsync(x => x.Id == command.ParentPersonId && x.LineageId == command.LineageId, cancellationToken)
            ?? throw new InvalidOperationException("父人物不存在或不属于当前谱系。");
        var placement = await db.Placements.SingleOrDefaultAsync(x => x.Id == command.ParentPlacementId && x.LineageId == command.LineageId, cancellationToken)
            ?? throw new InvalidOperationException("当前父位置不存在或不属于当前谱系。");
        OrdinaryChildRules.ValidateFather(parent, placement, command.LineageId);
        if (command.SelectedTiaoPlacementId is Guid selected && !await db.TiaoSuccessions.AnyAsync(x => x.LineageId == command.LineageId && x.ChildId == parent.Id && x.TiaoPlacementId == selected && x.SourcePlacementId == placement.Id, cancellationToken))
            throw new InvalidOperationException("所选祧位或原承接位置已变化，请重新发起录入。");
        if (parent.ExplicitGeneration != command.ExpectedParentGeneration) throw new InvalidOperationException("父亲世代已变化，请重新发起录入。");
        var parentPositionCount = await db.Placements.CountAsync(x => x.LineageId == command.LineageId && x.PersonId == parent.Id, cancellationToken);
        var combined = parentPositionCount == 3 && await (from s in db.Successions join t in db.TiaoSuccessions on new { s.LineageId, s.ChildId } equals new { t.LineageId, t.ChildId } where s.LineageId == command.LineageId && s.ChildId == parent.Id && s.HeirPlacementId == placement.Id && t.SourcePlacementId == placement.Id && s.BirthPlacementId != t.TiaoPlacementId && t.TiaoPlacementId != s.HeirPlacementId select s.Id).AnyAsync(cancellationToken);
        if (parentPositionCount != 1 && !combined && (parentPositionCount != 2 || !await db.Successions.AnyAsync(x => x.LineageId == command.LineageId && x.ChildId == parent.Id && x.HeirPlacementId == placement.Id, cancellationToken) && !await db.TiaoSuccessions.AnyAsync(x => x.LineageId == command.LineageId && x.ChildId == parent.Id && x.SourcePlacementId == placement.Id, cancellationToken)))
            throw new InvalidOperationException("多位置后代承接尚未接入，请先核实当前父位置。");
        var (group, spouses) = await SpouseOrderQueries.Read(db, command.LineageId, parent.Id, cancellationToken);
        if ((group?.Revision ?? 0) != command.ExpectedSpouseRevision) throw new InvalidOperationException("配偶顺序已变化，请重新发起子女录入。");
        Person? mother = null;
        if (spouses.Count > 0)
        {
            mother = await db.People.SingleOrDefaultAsync(x => x.Id == spouses[0].Union.SpouseId && x.LineageId == command.LineageId, cancellationToken)
                ?? throw new InvalidOperationException("首位配偶资料不存在，请先核实。");
            if (mother.Sex != PersonSex.Female) throw new InvalidOperationException("首位配偶与生母角色不一致，请先核实资料。");
        }
        var siblings = await (from p in db.Placements where p.LineageId == command.LineageId && p.ParentPlacementId == placement.Id
            join person in db.People on new { p.LineageId, Id = p.PersonId } equals new { person.LineageId, person.Id }
            select new { person.Sex, Placement = p }).ToListAsync(cancellationToken);
        var ordered = siblings.OrderBy(x => x.Placement.Position).ToArray();
        if (ordered.Any(x => x.Sex == PersonSex.Unknown || x.Placement.Position is null) ||
            !ordered.Select(x => x.Placement.Position!.Value).SequenceEqual(Enumerable.Range(1, siblings.Count)) ||
            !ordered.Select(x => x.Sex).SequenceEqual(ordered.Select(x => x.Sex).Order()))
            throw new InvalidOperationException("子女排序或性别尚不能安全确认，请先核实。");
        var position = ordered.Count(x => x.Sex == PersonSex.Male) + 1;
        foreach (var sibling in ordered.Where(x => x.Sex == PersonSex.Female)) sibling.Placement.SetPosition(sibling.Placement.Position!.Value + 1);
        var child = new Person(Guid.NewGuid(), command.LineageId, command.Name, PersonSex.Male);
        child.SetGeneration(command.Generation!.Value);
        var childPlacement = new Placement(Guid.NewGuid(), command.LineageId, child.Id, placement.Id, position);
        db.People.Add(child); db.Placements.Add(childPlacement);
        db.BiologicalParents.Add(new BiologicalParent(Guid.NewGuid(), command.LineageId, child.Id, parent.Id, ParentRole.Father));
        if (mother is not null) db.BiologicalParents.Add(new BiologicalParent(Guid.NewGuid(), command.LineageId, child.Id, mother.Id, ParentRole.Mother));
        db.ChildReceipts.Add(new ChildReceipt { OperationId=command.OperationId, GenealogyId=command.GenealogyId, LineageId=command.LineageId,
            ParentPersonId=command.ParentPersonId, ParentPlacementId=command.ParentPlacementId, SelectedTiaoPlacementId=command.SelectedTiaoPlacementId, NameMode=command.NameMode, Name=command.Name,
            PersonId=child.Id, PlacementId=childPlacement.Id, ExpectedSpouseRevision=command.ExpectedSpouseRevision, Generation=command.Generation, ExpectedParentGeneration=command.ExpectedParentGeneration });
        await ChildOrderVersions.Touch(db, command.LineageId, placement.Id, cancellationToken);
        await db.SaveChangesAsync(cancellationToken); await tx.CommitAsync(cancellationToken);
        return new(child.Id, childPlacement.Id, false);
    }
    public async Task<IReadOnlyList<ChildNode>> ReadAsync(Guid genealogyId, Guid lineageId, CancellationToken cancellationToken)
    {
        await using var db = database.OpenContext();
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await db.Lineages.AsNoTracking().AnyAsync(x => x.Id == lineageId && x.GenealogyId == genealogyId, cancellationToken)) throw new InvalidOperationException("目标谱系不存在。");
        var placements = await (from p in db.Placements.AsNoTracking()
                           join person in db.People.AsNoTracking() on new { p.LineageId, Id = p.PersonId } equals new { person.LineageId, person.Id }
                           where p.LineageId == lineageId && p.ParentPlacementId != null
                           select new { person.Id, PlacementId = p.Id, ParentPlacementId = p.ParentPlacementId!.Value, person.Name, Position = p.Position!.Value, person.MotherExplicitlyCleared, person.Sex, person.ExplicitGeneration }).ToListAsync(cancellationToken);
        var allPlacements = await db.Placements.AsNoTracking().Where(x => x.LineageId == lineageId).ToListAsync(cancellationToken);
        var relations = await db.BiologicalParents.AsNoTracking().Where(x => x.LineageId == lineageId).ToListAsync(cancellationToken);
        var successions = await db.Successions.AsNoTracking().Where(x => x.LineageId == lineageId).ToListAsync(cancellationToken);
        var tiaos = await db.TiaoSuccessions.AsNoTracking().Where(x => x.LineageId == lineageId).ToListAsync(cancellationToken);
        var displayNames = await PersonDisplayNames.ReadAsync(db, lineageId, cancellationToken);
        var nodes = new List<ChildNode>();
        foreach (var p in placements)
        {
            var parent = allPlacements.SingleOrDefault(x => x.Id == p.ParentPlacementId) ?? throw new InvalidOperationException("父位置不存在，无法读取子女。");
            var succession = successions.SingleOrDefault(x => x.HeirPlacementId == p.PlacementId || x.BirthPlacementId == p.PlacementId);
            var heir = succession?.HeirPlacementId == p.PlacementId;
            var tiao = tiaos.SingleOrDefault(x => x.TiaoPlacementId == p.PlacementId);
            var father = relations.SingleOrDefault(x => x.ChildId == p.Id && x.ParentId == parent.PersonId && x.Role == ParentRole.Father);
            if (heir ? succession!.ChildId != p.Id || succession.HeirFatherId != parent.PersonId || succession.HeirFatherPlacementId != parent.Id : tiao is not null ? tiao.ChildId != p.Id || tiao.FatherId != parent.PersonId || tiao.FatherPlacementId != parent.Id : father is null)
                throw new InvalidOperationException("父子关系与位置不一致，无法读取子女。");
            var mother = relations.SingleOrDefault(x => x.ChildId == p.Id && x.Role == ParentRole.Mother);
            if (p.MotherExplicitlyCleared && mother is not null) throw new InvalidOperationException("生母清空状态与关系不一致，请先核实。");
            nodes.Add(new(p.Id, p.PlacementId, p.ParentPlacementId, p.Name, p.Position, heir ? succession!.Id : tiao?.Id ?? father!.Id, mother?.ParentId, p.MotherExplicitlyCleared, p.Sex, p.ExplicitGeneration, heir ? ChildPositionKind.Succession : tiao is not null ? ChildPositionKind.Tiao : succession is null ? ChildPositionKind.Ordinary : ChildPositionKind.BirthReference, succession?.Id, tiao?.SourcePlacementId, PersonDisplayNames.GenealogyName(displayNames, p.Id, p.Name)));
        }
        await tx.CommitAsync(cancellationToken); return nodes.AsReadOnly();
    }
}
