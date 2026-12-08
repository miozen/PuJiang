using Microsoft.EntityFrameworkCore;
using PuJiang.Domain;
using PuJiang.V1.Application;
using PuJiang.V1.Persistence;
using Xunit;

namespace PuJiang.Tests;

public sealed class V1SearchLocationTests
{
    [Fact]
    public async Task Heir_and_tiao_candidates_hide_only_sources_birth_father_by_identity()
    {
        using var db = IsolatedTestDatabase.CreateNew(); var g = Guid.NewGuid(); var l = Guid.NewGuid();
        var father = Guid.NewGuid(); var other = Guid.NewGuid(); var child = Guid.NewGuid();
        var fp = Guid.NewGuid(); var fp2 = Guid.NewGuid(); var otherPlace = Guid.NewGuid(); var cp = Guid.NewGuid();
        await using (var c = db.OpenContext())
        {
            await c.Database.EnsureCreatedAsync(); c.Genealogies.Add(new(g, "虚构", "冯")); c.Lineages.Add(new(l, g, "虚构"));
            var a = new Person(father, l, "同名父亲", PersonSex.Male); a.SetGeneration(1);
            var b = new Person(other, l, "同名父亲", PersonSex.Male); b.SetGeneration(1);
            var d = new Person(child, l, "虚构子", PersonSex.Male); d.SetGeneration(2);
            c.People.AddRange(a, b, d);
            c.Placements.AddRange(new Placement(fp, l, father), new Placement(fp2, l, father), new Placement(otherPlace, l, other), new Placement(cp, l, child, fp, 1));
            c.BiologicalParents.Add(new(Guid.NewGuid(), l, child, father, ParentRole.Father)); await c.SaveChangesAsync();
        }
        var app = new SearchLocationApplication(new IsolatedSearchLocationStore(db));
        foreach (var operation in new[] { "tiao", "succession" })
        {
            var all = await app.SearchAttachCandidatesAsync(g, l, child, operation, "");
            Assert.DoesNotContain(all, x => x.PersonId == father);
            Assert.Contains(all, x => x.PersonId == other && x.PlacementId == otherPlace);
            Assert.All(all, x => { Assert.DoesNotContain("路径：", x.Label); Assert.DoesNotContain("位置：", x.Label); Assert.Contains("世", x.Label); Assert.Contains("父：", x.Label); });
            var matching = await app.SearchAttachCandidatesAsync(g, l, child, operation, "同名父亲");
            Assert.Single(matching); Assert.Equal(other, matching[0].PersonId);
        }
        var ordinary = await app.SearchAttachCandidatesAsync(g, l, child, "birth", "同名父亲");
        Assert.Equal(2, ordinary.Count(x => x.PersonId == father)); Assert.Contains(ordinary, x => x.PersonId == other);
        Assert.Equal(3, ordinary.Select(x => x.PlacementId).Distinct().Count());
        Assert.All(ordinary, x => Assert.Equal("同名父亲 · 第1世 · 父：未记录", x.Label));
        await using (var c = db.OpenContext()) { c.BiologicalParents.RemoveRange(c.BiologicalParents.Where(x => x.ChildId == child)); await c.SaveChangesAsync(); }
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.SearchAttachCandidatesAsync(g, l, child, "tiao", ""));
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.SearchAttachCandidatesAsync(g, l, child, "succession", ""));
    }
    [Theory]
    [InlineData("succession")]
    [InlineData("tiao")]
    public async Task Attachment_defaults_to_previous_generation_but_searches_other_generations(string operation)
    {
        using var db = IsolatedTestDatabase.CreateNew(); var g = Guid.NewGuid(); var l = Guid.NewGuid();
        var father = Guid.NewGuid(); var source = Guid.NewGuid(); var prior = Guid.NewGuid();
        var earlier = Guid.NewGuid(); var same = Guid.NewGuid(); var later = Guid.NewGuid(); var unknown = Guid.NewGuid();
        await using (var c = db.OpenContext())
        {
            await c.Database.EnsureCreatedAsync(); c.Genealogies.Add(new(g, "虚构", "冯")); c.Lineages.Add(new(l, g, "虚构"));
            foreach (var (id, name, generation) in new[] { (father, "同名生父", (int?)3), (source, "来源", 4), (prior, "同名上一世", 3), (earlier, "同名更早", 2), (same, "同名同世", 4), (later, "同名后世", 5), (unknown, "同名未记录", null) })
            {
                var person = new Person(id, l, name, PersonSex.Male); if (generation is int n) person.SetGeneration(n);
                c.People.Add(person); c.Placements.Add(new Placement(Guid.NewGuid(), l, id));
            }
            c.BiologicalParents.Add(new(Guid.NewGuid(), l, source, father, ParentRole.Father)); await c.SaveChangesAsync();
        }
        var app = new SearchLocationApplication(new IsolatedSearchLocationStore(db));
        var defaults = await app.SearchAttachCandidatesAsync(g, l, source, operation, " ");
        Assert.Single(defaults); Assert.Equal(prior, defaults[0].PersonId);
        var found = await app.SearchAttachCandidatesAsync(g, l, source, operation, "同名");
        Assert.Equal(new[] { prior, earlier, same, later, unknown }.Order(), found.Select(x => x.PersonId).Order());
        Assert.DoesNotContain(found, x => x.PersonId == father);
        var ordinary = await app.SearchAttachCandidatesAsync(g, l, source, "birth", "");
        Assert.Equal(7, ordinary.Count);
        await using (var c = db.OpenContext()) { var p = await c.People.SingleAsync(x => x.Id == source); p.SetGeneration(1); await c.SaveChangesAsync(); }
        Assert.Empty(await app.SearchAttachCandidatesAsync(g, l, source, operation, ""));
        Assert.Equal(5, (await app.SearchAttachCandidatesAsync(g, l, source, operation, "同名")).Count);
    }

    [Fact]
    public async Task Attachment_candidate_projection_includes_all_positions_but_not_spouse_only_people()
    {
        using var db = IsolatedTestDatabase.CreateNew();
        var g = Guid.NewGuid(); var l = Guid.NewGuid(); var father = Guid.NewGuid(); var fp = Guid.NewGuid();
        var heirFather = Guid.NewGuid(); var hp = Guid.NewGuid();
        await using (var c = db.OpenContext())
        {
            await c.Database.EnsureCreatedAsync();
            c.Genealogies.Add(new(g, "虚构", "冯")); c.Lineages.Add(new(l, g, "虚构"));
            var a = new Person(father, l, "冯同名", PersonSex.Male); a.SetGeneration(1);
            var b = new Person(heirFather, l, "冯同名", PersonSex.Male); b.SetGeneration(1);
            c.People.AddRange(a, b); c.Placements.AddRange(new Placement(fp, l, father), new Placement(hp, l, heirFather));
            await c.SaveChangesAsync();
        }
        var child = await new ChildApplication(new IsolatedChildStore(db)).ExecuteAsync(new(Guid.NewGuid(), g, l, father, fp, RootNameMode.Named, "冯子", 0, 2, 1));
        var succession = new SuccessionApplication(new IsolatedSuccessionStore(db));
        var preview = await succession.PreviewAsync(g, l, child.PersonId, child.PlacementId, hp);
        var heir = await succession.CreateAsync(new(Guid.NewGuid(), g, l, child.PersonId, child.PlacementId, hp, preview.Evidence));
        var spouse = await new SpouseApplication(new IsolatedSpouseStore(db)).AddAsync(new(Guid.NewGuid(), g, l, father, fp, RootNameMode.Named, "虚构配偶"));
        var store = new SearchLocationApplication(new IsolatedSearchLocationStore(db));
        var all = await store.SearchPlacementsAsync(g, l, "  ");
        Assert.Equal(4, all.Count);
        Assert.DoesNotContain(all, x => x.PersonId == spouse.PersonId || x.SpouseId != null);
        Assert.Empty(await store.SearchPlacementsAsync(g, l, "虚构配偶"));
        var spouseResult = Assert.Single(await store.SearchAsync(g, l, "虚构配偶"));
        Assert.Equal("虚构配偶 · 配偶：冯同名", spouseResult.Label);
        Assert.Equal(spouse.PersonId, spouseResult.SpouseId); Assert.Equal(spouse.UnionId, spouseResult.UnionId);
        Assert.Equal(2, (await store.SearchPlacementsAsync(g, l, " 同名 ")).Count);
        var positions = await store.SearchPlacementsAsync(g, l, "冯子");
        Assert.Equal(2, positions.Count);
        Assert.Contains(positions, x => x.PlacementId == child.PlacementId && x.Label.Contains("父：冯同名"));
        Assert.Contains(positions, x => x.PlacementId == heir.HeirPlacementId && x.Label.Contains("父：冯同名"));
        Assert.All(positions, x => { Assert.DoesNotContain("路径：", x.Label); Assert.DoesNotContain(x.PlacementId.ToString("D"), x.Label); });
    }
    [Fact]
    public async Task Search_distinguishes_namesakes_and_rechecks_changed_context_with_lineage_isolation()
    {
        using var db = IsolatedTestDatabase.CreateNew();
        var g = Guid.NewGuid(); var l = Guid.NewGuid(); var other = Guid.NewGuid();
        var parent = Guid.NewGuid(); var parentPlace = Guid.NewGuid(); var first = Guid.NewGuid(); var firstPlace = Guid.NewGuid();
        var second = Guid.NewGuid(); var secondPlace = Guid.NewGuid(); var outside = Guid.NewGuid();
        await using (var c = db.OpenContext())
        {
            await c.Database.EnsureCreatedAsync(); c.Genealogies.Add(new(g, "虚构", "冯"));
            c.Lineages.AddRange(new Lineage(l, g, "一谱"), new Lineage(other, g, "二谱"));
            var p = new Person(parent, l, "冯父", PersonSex.Male); p.SetGeneration(1);
            var a = new Person(first, l, "冯同名", PersonSex.Male); a.SetGeneration(2);
            var b = new Person(second, l, "冯同名", PersonSex.Male); b.SetGeneration(2);
            var o = new Person(outside, other, "冯同名", PersonSex.Male); o.SetGeneration(1);
            c.People.AddRange(p, a, b, o);
            c.Placements.AddRange(new Placement(parentPlace, l, parent), new Placement(firstPlace, l, first, parentPlace, 1), new Placement(secondPlace, l, second, parentPlace, 2), new Placement(Guid.NewGuid(), other, outside));
            await c.SaveChangesAsync();
        }
        var search = new SearchLocationApplication(new IsolatedSearchLocationStore(db));
        var initial = await search.SearchAsync(g, l, " 同名 ");
        Assert.Equal(2, initial.Count); Assert.DoesNotContain(initial, x => x.PersonId == outside);
        Assert.All(initial, x => Assert.Equal("冯同名 · 第2世 · 父：冯父", x.Label));
        Assert.Equal(2, initial.Select(x => x.PlacementId).Distinct().Count());
        Assert.Empty(await search.SearchAsync(g, l, "tongming"));
        var previous = Assert.Single(initial, x => x.PersonId == first);
        await using (var c = db.OpenContext()) { var place = await c.Placements.SingleAsync(x => x.Id == firstPlace); place.Detach(); await c.SaveChangesAsync(); }
        var updated = await search.SearchAsync(g, l, "同名");
        Assert.DoesNotContain(previous, updated);
        Assert.Contains(updated, x => x.PersonId == first && x.PlacementId == firstPlace);
        Assert.Single(await search.SearchAsync(g, other, "同名"));
    }
    [Fact]
    public async Task Search_lists_birth_heir_and_tiao_positions_without_merging_identity()
    {
        using var db = IsolatedTestDatabase.CreateNew();
        var g=Guid.NewGuid(); var l=Guid.NewGuid(); var father=Guid.NewGuid(); var fp=Guid.NewGuid();
        var target=Guid.NewGuid(); var tp=Guid.NewGuid();
        await using (var c=db.OpenContext())
        {
            await c.Database.EnsureCreatedAsync(); c.Genealogies.Add(new(g,"虚构","冯")); c.Lineages.Add(new(l,g,"虚构"));
            var a=new Person(father,l,"冯生父",PersonSex.Male); a.SetGeneration(1);
            var b=new Person(target,l,"冯继父",PersonSex.Male); b.SetGeneration(1);
            c.People.AddRange(a,b); c.Placements.AddRange(new Placement(fp,l,father),new Placement(tp,l,target)); await c.SaveChangesAsync();
        }
        var children=new ChildApplication(new IsolatedChildStore(db));
        var one=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,father,fp,RootNameMode.Named,"冯嗣子",0,2,1));
        var two=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,father,fp,RootNameMode.Named,"冯祧子",0,2,1));
        var succession=new SuccessionApplication(new IsolatedSuccessionStore(db));
        var heirPreview=await succession.PreviewAsync(g,l,one.PersonId,one.PlacementId,tp);
        var heir=await succession.CreateAsync(new(Guid.NewGuid(),g,l,one.PersonId,one.PlacementId,tp,heirPreview.Evidence));
        var tiao=new TiaoApplication(new IsolatedTiaoStore(db));
        var tiaoPreview=await tiao.PreviewAsync(g,l,two.PersonId,two.PlacementId,tp);
        var tiaoResult=await tiao.CreateAsync(new(Guid.NewGuid(),g,l,two.PersonId,two.PlacementId,tp,Array.Empty<Guid>(),tiaoPreview.Evidence));
        var search=new SearchLocationApplication(new IsolatedSearchLocationStore(db));
        var heirs=await search.SearchAsync(g,l,"嗣子"); var tiaos=await search.SearchAsync(g,l,"祧子");
        Assert.Equal(2,heirs.Count); Assert.All(heirs,x=>Assert.Equal(one.PersonId,x.PersonId));
        Assert.Contains(heirs,x=>x.PlacementId==one.PlacementId && x.Label.Contains("父：冯生父"));
        Assert.Contains(heirs,x=>x.PlacementId==heir.HeirPlacementId && x.Label.Contains("父：冯继父"));
        Assert.Equal(2,tiaos.Count); Assert.All(tiaos,x=>Assert.Equal(two.PersonId,x.PersonId));
        Assert.Contains(tiaos,x=>x.PlacementId==two.PlacementId);
        Assert.Contains(tiaos,x=>x.PlacementId==tiaoResult.PlacementId && x.Label.Contains("父：冯继父"));
    }
}
