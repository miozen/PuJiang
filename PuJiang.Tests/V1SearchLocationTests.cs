using Microsoft.EntityFrameworkCore;
using PuJiang.Domain;
using PuJiang.V1.Application;
using PuJiang.V1.Persistence;
using Xunit;

namespace PuJiang.Tests;

public sealed class V1SearchLocationTests
{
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
        Assert.Contains(firstPlace.ToString("D"), Assert.Single(initial, x => x.PersonId == first).Label);
        Assert.Contains(secondPlace.ToString("D"), Assert.Single(initial, x => x.PersonId == second).Label);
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
        Assert.Contains(heirs,x=>x.PlacementId==one.PlacementId && x.Label.Contains("出生引用"));
        Assert.Contains(heirs,x=>x.PlacementId==heir.HeirPlacementId && x.Label.Contains("嗣位"));
        Assert.Equal(2,tiaos.Count); Assert.All(tiaos,x=>Assert.Equal(two.PersonId,x.PersonId));
        Assert.Contains(tiaos,x=>x.PlacementId==two.PlacementId);
        Assert.Contains(tiaos,x=>x.PlacementId==tiaoResult.PlacementId && x.Label.Contains("祧位"));
    }
}