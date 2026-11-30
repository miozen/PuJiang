using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PuJiang.Domain;
using PuJiang.V1.Application;

namespace PuJiang.V1.Persistence;

public sealed class IsolatedTiaoStore(IsolatedTestDatabase database) : ITiaoStore
{
    internal Func<Task>? AfterCreateCommitForTest { get; set; }
    internal Func<Task>? BeforeReceiptForTest { get; set; }
    public async Task<bool> HasReceiptAsync(Guid operationId, CancellationToken ct)
    { if (BeforeReceiptForTest is not null) await BeforeReceiptForTest(); await using var db = database.OpenContext(); return await db.ChildOrderReceipts.AsNoTracking().AnyAsync(x => x.OperationId == operationId && (x.Payload.StartsWith("tiao:") || x.Payload.StartsWith("tiao-mothers:")), ct); }
    private sealed record State(Person Child, Person Father, List<Placement> Places, List<Person> People, List<MotherCandidate> Candidates, int Descendants, Guid CarrierPlacementId, string Evidence);
    private static async Task<List<MotherCandidate>> Candidates(V1Context db, Guid lineage, Guid father, Guid child, List<Person> people, List<SpouseUnion> unions, CancellationToken ct)
    {
        var candidates = unions.Select(x => people.SingleOrDefault(p => p.Id == x.SpouseId)).Where(x => x is not null && x.Sex == PersonSex.Female && x.Id != child).Select(x => new MotherCandidate(x!.Id, x.Name)).ToList();
        try
        {
            var (_, order) = await SpouseOrderQueries.Read(db, lineage, father, ct);
            var rank = order.Select((x, i) => (x.Union.SpouseId, Index: i)).ToDictionary(x => x.SpouseId, x => x.Index);
            return candidates.OrderBy(x => rank[x.PersonId]).ToList();
        }
        catch (InvalidOperationException)
        {
            // An invalid order never prevents selection and never chooses a default spouse.
            return candidates.OrderBy(x => x.Name, StringComparer.Ordinal).ThenBy(x => x.PersonId).ToList();
        }
    }
    private static async Task<State> Load(V1Context db, Guid g, Guid l, Guid childId, Guid sourceId, Guid fatherPlaceId, CancellationToken ct)
    {
        if (new[] { g, l, childId, sourceId, fatherPlaceId }.Contains(Guid.Empty)) throw new ArgumentException("祧继上下文无效。");
        if (!await db.Lineages.AnyAsync(x => x.Id == l && x.GenealogyId == g, ct)) throw new InvalidOperationException("谱系已失效。");
        var places = await db.Placements.Where(x => x.LineageId == l).ToListAsync(ct);
        var people = await db.People.AsNoTracking().Where(x => x.LineageId == l).ToListAsync(ct);
        var source = places.SingleOrDefault(x => x.Id == sourceId && x.PersonId == childId) ?? throw new InvalidOperationException("来源位置已失效。");
        var target = places.SingleOrDefault(x => x.Id == fatherPlaceId) ?? throw new InvalidOperationException("祧父位置已失效。");
        var child = people.Single(x => x.Id == childId); var father = people.Single(x => x.Id == target.PersonId);
        if (child.Sex == PersonSex.Unknown || child.ExplicitGeneration is null) throw new InvalidOperationException("来源人物或世代不符合本批范围。");
        if (childId == father.Id) throw AttachCandidateRejection.Create("self", "不能选择本人作为祧父。");
        if (father.Sex != PersonSex.Male) throw AttachCandidateRejection.Create("father_role", "祧父须为男性。");
        if (father.ExplicitGeneration is null) throw AttachCandidateRejection.Create("father_generation", "祧父世代未记录。");
        var relations = await db.Successions.AsNoTracking().Where(x => x.LineageId == l && (x.ChildId == childId || x.ChildId == father.Id)).ToListAsync(ct);
        var heir = relations.SingleOrDefault(x => x.ChildId == childId);
        var tiaos = await db.TiaoSuccessions.AsNoTracking().Where(x => x.LineageId == l && (x.ChildId == childId || x.ChildId == father.Id)).ToListAsync(ct);
        if (tiaos.Any(x => x.ChildId == childId)) throw new InvalidOperationException("来源已有祧继，不在本批范围。");
        if (places.Count(x => x.PersonId == father.Id) != 1 || relations.Any(x => x.ChildId == father.Id) || tiaos.Any(x => x.ChildId == father.Id)) throw AttachCandidateRejection.Create("multiple_positions", "祧父特殊位置不在本批范围。");
        var parents = await db.BiologicalParents.AsNoTracking().Where(x => x.LineageId == l && x.ChildId == childId).ToListAsync(ct);
        var bio = parents.SingleOrDefault(x => x.Role == ParentRole.Father) ?? throw new InvalidOperationException("生父关系不存在。");
        var carrier = source;
        if (heir is null)
        {
            if (places.Count(x => x.PersonId == childId) != 1 || source.ParentPlacementId is not Guid parent || places.Single(x => x.Id == parent).PersonId != bio.ParentId) throw new InvalidOperationException("来源生父关系或目标位置无效。");
            if (parent == target.Id) throw AttachCandidateRejection.Create("birth_father", "生父不能作为祧父。");
        }
        else
        {
            var own = places.Where(x => x.PersonId == childId).ToArray();
            if (own.Length != 2 || source.Id != heir.BirthPlacementId && source.Id != heir.HeirPlacementId) throw new InvalidOperationException("来源位置不符合本批范围。");
            if (father.Id == bio.ParentId) throw AttachCandidateRejection.Create("birth_father", "生父不能作为祧父。");
            if (father.Id == heir.HeirFatherId) throw AttachCandidateRejection.Create("heir_father", "嗣父不能作为祧父。");
            var birth = own.SingleOrDefault(x => x.Id == heir.BirthPlacementId) ?? throw new InvalidOperationException("出生位置已失效。");
            carrier = own.SingleOrDefault(x => x.Id == heir.HeirPlacementId) ?? throw new InvalidOperationException("承接位置已失效。");
            if (birth.ParentPlacementId is Guid bp && places.Single(x => x.Id == bp).PersonId != bio.ParentId || carrier.ParentPlacementId is Guid hp && hp != heir.HeirFatherPlacementId || places.Any(x => x.ParentPlacementId == birth.Id)) throw new InvalidOperationException("位置与父母或后代承接不一致。");
        }
        var branch = new HashSet<Guid> { carrier.Id }; var queue = new Queue<Guid>(); queue.Enqueue(carrier.Id);
        while (queue.TryDequeue(out var id)) foreach (var p in places.Where(x => x.ParentPlacementId == id)) { if (!branch.Add(p.Id)) throw new InvalidOperationException("位置存在循环。"); queue.Enqueue(p.Id); }
        if (branch.Contains(target.Id)) throw AttachCandidateRejection.Create("branch_cycle", "不能挂接到本人或后代。");
        var targetOrder = await IsolatedChildOrderStore.Load(db, g, l, target.Id, ct);
        var unions = await db.SpouseUnions.AsNoTracking().Where(x => x.LineageId == l && x.FatherId == father.Id).ToListAsync(ct);
        var candidates = await Candidates(db, l, father.Id, childId, people, unions, ct);
        var evidence = JsonSerializer.Serialize(new { Child = child.Id, child.Name, child.Sex, child.ExplicitGeneration, child.MotherExplicitlyCleared, Father = father.Id, FatherName = father.Name, FatherSex = father.Sex, FatherGeneration = father.ExplicitGeneration, Parents = parents.OrderBy(x => x.Id).Select(x => new { x.Id, x.ParentId, x.Role }).ToArray(), Heir = heir is null ? null : new { heir.Id, heir.BirthPlacementId, heir.HeirPlacementId, heir.HeirFatherId, heir.HeirFatherPlacementId, heir.HeirMotherId, heir.MotherExplicitlyCleared }, Carrier = carrier.Id, Places = places.OrderBy(x => x.Id).Select(x => new { x.Id, x.PersonId, x.ParentPlacementId, x.Position }).ToArray(), Unions = unions.OrderBy(x => x.Id).Select(x => new { x.Id, x.SpouseId }).ToArray(), Candidates = candidates, targetOrder.Revision, Order = IsolatedChildOrderStore.Evidence(targetOrder.Items) });
        return new(child, father, places, people, candidates, branch.Count - 1, carrier.Id, evidence);
    }
    public async Task<TiaoPreview> PreviewAsync(Guid g, Guid l, Guid child, Guid source, Guid father, CancellationToken ct)
    {
        await using var db = database.OpenContext(); await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await Load(db, g, l, child, source, father, ct); await tx.CommitAsync(ct); return new(s.Child.Name, s.Father.Name, s.Candidates, s.Descendants, s.Evidence, s.CarrierPlacementId);
    }
    public async Task<TiaoCreated> CreateAsync(CreateTiao c, CancellationToken ct)
    {
        if (c.OperationId == Guid.Empty || c.MotherIds is null || c.MotherIds.Any(x => x == Guid.Empty) || c.MotherIds.Distinct().Count() != c.MotherIds.Count || string.IsNullOrEmpty(c.Evidence)) throw new ArgumentException("祧继提交无效。");
        await using var db = database.OpenContext(); await using var tx = await db.Database.BeginTransactionAsync(ct); var payload = "tiao:" + JsonSerializer.Serialize(c);
        var receipt = await db.ChildOrderReceipts.SingleOrDefaultAsync(x => x.OperationId == c.OperationId, ct);
        if (receipt is not null) { if (receipt.Payload != payload) throw new InvalidOperationException("操作身份已用于其他输入。"); var prior = await db.TiaoSuccessions.SingleAsync(x => x.LineageId == c.LineageId && x.ChildId == c.ChildId, ct); return new(prior.Id, prior.TiaoPlacementId, true); }
        var s = await Load(db, c.GenealogyId, c.LineageId, c.ChildId, c.SourcePlacementId, c.FatherPlacementId, ct);
        if (s.Evidence != c.Evidence || c.MotherIds.Except(s.Candidates.Select(x => x.PersonId)).Any()) throw new InvalidOperationException("资料已变化或祧母无效，请重新确认。");
        var order = await IsolatedChildOrderStore.Load(db, c.GenealogyId, c.LineageId, c.FatherPlacementId, ct);
        var insert = order.Items.Count(x => x.Person.Sex <= s.Child.Sex); for (var i = insert; i < order.Items.Count; i++) order.Items[i].Place.SetPosition(i + 2);
        var place = Guid.NewGuid(); var relation = Guid.NewGuid(); db.Placements.Add(new Placement(place, c.LineageId, c.ChildId, c.FatherPlacementId, insert + 1));
        db.TiaoSuccessions.Add(new TiaoSuccession(relation, c.LineageId, c.ChildId, s.CarrierPlacementId, place, s.Father.Id, c.FatherPlacementId));
        foreach (var id in c.MotherIds) db.TiaoMothers.Add(new TiaoMother(c.LineageId, relation, id));
        await ChildOrderVersions.Touch(db, c.LineageId, c.FatherPlacementId, ct); db.ChildOrderReceipts.Add(new() { OperationId = c.OperationId, Payload = payload });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        if (AfterCreateCommitForTest is not null) await AfterCreateCommitForTest();
        return new(relation, place, false);
    }
    private static async Task<TiaoInfo> Info(V1Context db, TiaoSuccession relation, CancellationToken ct)
    {
        var unions = await db.SpouseUnions.AsNoTracking().Where(x => x.LineageId == relation.LineageId && x.FatherId == relation.FatherId).ToListAsync(ct);
        var people = await db.People.AsNoTracking().Where(x => x.LineageId == relation.LineageId).ToListAsync(ct);
        var candidates = await Candidates(db, relation.LineageId, relation.FatherId, relation.ChildId, people, unions, ct);
        var mothers = await db.TiaoMothers.AsNoTracking().Where(x => x.LineageId == relation.LineageId && x.TiaoSuccessionId == relation.Id).Select(x => x.MotherId).ToListAsync(ct); mothers.Sort();
        var father = await db.BiologicalParents.AsNoTracking().SingleOrDefaultAsync(x => x.LineageId == relation.LineageId && x.ChildId == relation.ChildId && x.Role == ParentRole.Father, ct);
        var birthFatherName = father is null ? null : people.SingleOrDefault(x => x.Id == father.ParentId)?.Name ?? throw new InvalidOperationException("生父资料不存在。");
        var evidence = JsonSerializer.Serialize(new { relation.Id, Candidates = candidates, Mothers = mothers });
        return new(relation.Id, relation.ChildId, relation.SourcePlacementId, relation.TiaoPlacementId, relation.FatherId, relation.FatherPlacementId, candidates, mothers, evidence, birthFatherName);
    }
    public async Task<TiaoInfo?> ReadAsync(Guid g, Guid l, Guid place, CancellationToken ct)
    {
        await using var db = database.OpenContext(); await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await db.Lineages.AnyAsync(x => x.Id == l && x.GenealogyId == g, ct)) throw new InvalidOperationException("谱系不存在。");
        var relation = await db.TiaoSuccessions.AsNoTracking().SingleOrDefaultAsync(x => x.LineageId == l && (x.SourcePlacementId == place || x.TiaoPlacementId == place), ct);
        var result = relation is null ? null : await Info(db, relation, ct); await tx.CommitAsync(ct); return result;
    }
    public async Task SetMothersAsync(SetTiaoMothers c, CancellationToken ct)
    {
        if (c.OperationId == Guid.Empty || c.MotherIds is null || c.MotherIds.Any(x => x == Guid.Empty) || c.MotherIds.Distinct().Count() != c.MotherIds.Count) throw new ArgumentException("祧母操作无效。");
        await using var db = database.OpenContext(); await using var tx = await db.Database.BeginTransactionAsync(ct); var payload = "tiao-mothers:" + JsonSerializer.Serialize(c);
        var receipt = await db.ChildOrderReceipts.SingleOrDefaultAsync(x => x.OperationId == c.OperationId, ct); if (receipt is not null) { if (receipt.Payload != payload) throw new InvalidOperationException("操作身份已用于其他输入。"); return; }
        if (!await db.Lineages.AnyAsync(x => x.Id == c.LineageId && x.GenealogyId == c.GenealogyId, ct)) throw new InvalidOperationException("谱系不存在。");
        var relation = await db.TiaoSuccessions.SingleOrDefaultAsync(x => x.Id == c.RelationId && x.LineageId == c.LineageId, ct) ?? throw new InvalidOperationException("祧继关系不存在。");
        var info = await Info(db, relation, ct); if (info.Evidence != c.Evidence || c.MotherIds.Except(info.Candidates.Select(x => x.PersonId)).Any()) throw new InvalidOperationException("祧母资料已变化，请重新读取。");
        var existing = await db.TiaoMothers.Where(x => x.LineageId == c.LineageId && x.TiaoSuccessionId == c.RelationId).ToListAsync(ct); db.TiaoMothers.RemoveRange(existing.Where(x => !c.MotherIds.Contains(x.MotherId)));
        foreach (var id in c.MotherIds.Except(existing.Select(x => x.MotherId))) db.TiaoMothers.Add(new TiaoMother(c.LineageId, c.RelationId, id));
        db.ChildOrderReceipts.Add(new() { OperationId = c.OperationId, Payload = payload }); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }
}
