using Microsoft.EntityFrameworkCore;
using PuJiang.Domain;
using PuJiang.V1.Application;

namespace PuJiang.V1.Persistence;

// Read-only search in a single isolated database snapshot. No identity is inferred from a name.
public sealed class IsolatedSearchLocationStore(IsolatedTestDatabase database) : ISearchLocationStore
{
    public async Task<IReadOnlyList<SearchLocation>> SearchAsync(Guid genealogyId, Guid lineageId, string query, CancellationToken ct)
    {
        if (genealogyId == Guid.Empty || lineageId == Guid.Empty) throw new ArgumentException("谱系上下文无效。");
        if (string.IsNullOrWhiteSpace(query)) return Array.Empty<SearchLocation>();
        return await ReadAsync(genealogyId, lineageId, query.Trim(), true, null, ct);
    }

    // Attachment candidates must be real placements, including when no name is entered.
    public Task<IReadOnlyList<SearchLocation>> SearchPlacementsAsync(Guid genealogyId, Guid lineageId, string? query, CancellationToken ct = default)
    {
        if (genealogyId == Guid.Empty || lineageId == Guid.Empty) throw new ArgumentException("谱系上下文无效。");
        return ReadAsync(genealogyId, lineageId, query?.Trim() ?? string.Empty, false, null, ct);
    }

    public Task<IReadOnlyList<SearchLocation>> SearchAttachCandidatesAsync(Guid genealogyId, Guid lineageId, Guid sourcePersonId, string operation, string? query, CancellationToken ct = default)
    {
        if (genealogyId == Guid.Empty || lineageId == Guid.Empty || sourcePersonId == Guid.Empty) throw new ArgumentException("挂接来源无效。");
        return ReadAsync(genealogyId, lineageId, query?.Trim() ?? string.Empty, false, operation is "tiao" or "succession" ? sourcePersonId : null, ct);
    }

    private async Task<IReadOnlyList<SearchLocation>> ReadAsync(Guid genealogyId, Guid lineageId, string query, bool includeSpouses, Guid? excludeBirthFatherOf, CancellationToken ct)
    {
        await using var db = database.OpenContext();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await db.Lineages.AnyAsync(x => x.Id == lineageId && x.GenealogyId == genealogyId, ct)) throw new InvalidOperationException("谱系已失效。");
        var people = await db.People.AsNoTracking().Where(x => x.LineageId == lineageId).ToDictionaryAsync(x => x.Id, ct);
        var places = await db.Placements.AsNoTracking().Where(x => x.LineageId == lineageId).ToListAsync(ct);
        var byPlace = places.ToDictionary(x => x.Id);
        var successions = await db.Successions.AsNoTracking().Where(x => x.LineageId == lineageId).ToListAsync(ct);
        var tiaos = await db.TiaoSuccessions.AsNoTracking().Where(x => x.LineageId == lineageId).ToListAsync(ct);
        var parents = await db.BiologicalParents.AsNoTracking().Where(x => x.LineageId == lineageId && x.Role == ParentRole.Father).ToListAsync(ct);
        Guid? hiddenFather = null;
        int? defaultGeneration = null;
        if (excludeBirthFatherOf is Guid source)
        {
            if (!people.TryGetValue(source, out var sourcePerson)) throw new InvalidOperationException("来源人物已失效。");
            if (query.Length == 0)
                defaultGeneration = (sourcePerson.ExplicitGeneration ?? throw new InvalidOperationException("来源世代无法核实。")) - 1;
            hiddenFather = parents.SingleOrDefault(x => x.ChildId == source)?.ParentId ?? throw new InvalidOperationException("来源生父资料无法核实。");
        }
        var unions = await db.SpouseUnions.AsNoTracking().Where(x => x.LineageId == lineageId).ToListAsync(ct);
        var orders = await db.SpouseOrderEntries.AsNoTracking().Where(x => x.LineageId == lineageId).ToListAsync(ct);
        var results = new List<SearchLocation>();
        string Description(Placement place, bool concise = false)
        {
            var person = people[place.PersonId];
            var parent = place.ParentPlacementId is Guid parentId && byPlace.TryGetValue(parentId, out var parentPlace) && people.TryGetValue(parentPlace.PersonId, out var parentPerson) ? parentPerson.Name : place.ParentPlacementId is null ? parents.Where(x => x.ChildId == person.Id).Select(x => people.TryGetValue(x.ParentId, out var father) ? father.Name : "父资料缺失").SingleOrDefault() ?? "未记录" : "父位置缺失";
            var kind = successions.Any(x => x.BirthPlacementId == place.Id) ? "出生引用" : successions.Any(x => x.HeirPlacementId == place.Id) ? "嗣位" : tiaos.Any(x => x.TiaoPlacementId == place.Id) ? "祧位" : place.ParentPlacementId is null ? "根" : "普通位置";
            if (concise) return $"{person.Name} · {(person.ExplicitGeneration is int generationNumber ? $"第{generationNumber}世" : "世代未记录")} · 父：{parent}";
            var path = new List<string>(); var seen = new HashSet<Guid>(); var current = place;
            while (current.ParentPlacementId is Guid p)
            {
                if (!seen.Add(p)) { path.Add("位置循环"); break; }
                if (!byPlace.TryGetValue(p, out var ancestor) || !people.TryGetValue(ancestor.PersonId, out var ancestorPerson)) { path.Add("上级缺失"); break; }
                path.Add(ancestorPerson.Name); current = ancestor;
            }
            path.Reverse();
            return $"{person.Name} · {(person.ExplicitGeneration is int generation ? $"第{generation}世" : "世代未记录")} · 父：{parent} · {kind} · 路径：{(path.Count == 0 ? "独立根" : string.Join(" / ", path))} · 位置：{place.Id:D}";
        }
        string Evidence(Placement place)
        {
            var chain = new List<string>(); var seen = new HashSet<Guid>(); var current = place;
            while (true)
            {
                if (!seen.Add(current.Id)) { chain.Add("cycle:" + current.Id); break; }
                var person = people[current.PersonId];
                chain.Add(System.Text.Json.JsonSerializer.Serialize(new { current.Id, current.PersonId, current.ParentPlacementId, current.Position, person.Name, person.ExplicitGeneration, person.Sex }));
                if (current.ParentPlacementId is not Guid parent || !byPlace.TryGetValue(parent, out var next)) break;
                current = next;
            }
            return System.Text.Json.JsonSerializer.Serialize(new { Chain = chain, Description = Description(place), Fathers = parents.Where(x => x.ChildId == place.PersonId).Select(x => new { x.Id, x.ParentId }).ToArray() });
        }
        foreach (var place in places)
        {
            if (!people.TryGetValue(place.PersonId, out var person)) throw new InvalidOperationException("人物位置引用无效，请核实。");
            if (place.PersonId == hiddenFather || defaultGeneration is int generation && person.ExplicitGeneration != generation) continue;
            var description = Description(place);
            if (person.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                results.Add(new(genealogyId, lineageId, person.Id, place.Id, null, null, includeSpouses ? Description(place, true) : description, Evidence(place)));
            foreach (var union in includeSpouses ? unions.Where(x => x.FatherId == person.Id) : Enumerable.Empty<SpouseUnion>())
            {
                if (!people.TryGetValue(union.SpouseId, out var spouse)) throw new InvalidOperationException("配偶身份缺失，请核实。");
                if (!spouse.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
                if (person.Sex != PersonSex.Male || orders.Count(x => x.FatherId == person.Id && x.UnionId == union.Id) != 1)
                    throw new InvalidOperationException("配偶身份或排序异常，请核实。");
                var ordered = orders.Where(x => x.FatherId == person.Id).OrderBy(x => x.Position).ToArray();
                var groupUnions = unions.Where(x => x.FatherId == person.Id).ToArray();
                if (ordered.Length != groupUnions.Length || !ordered.Select(x => x.Position).SequenceEqual(Enumerable.Range(1, ordered.Length)) || !ordered.Select(x => x.UnionId).ToHashSet().SetEquals(groupUnions.Select(x => x.Id)))
                    throw new InvalidOperationException("配偶排序异常，请核实。");
                var label = $"{spouse.Name} · 配偶：{person.Name}";
                results.Add(new(genealogyId, lineageId, person.Id, place.Id, spouse.Id, union.Id, label, System.Text.Json.JsonSerializer.Serialize(new { Place = Evidence(place), spouse.Name, spouse.Sex, union.Id, Order = ordered.Select(x => new { x.UnionId, x.Position }).ToArray() })));
            }
        }
        await tx.CommitAsync(ct);
        return results.OrderBy(x => x.Label, StringComparer.Ordinal).ThenBy(x => x.PlacementId).ThenBy(x => x.UnionId).ToArray();
    }
}
