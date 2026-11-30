using Microsoft.EntityFrameworkCore;
using PuJiang.Domain;
using PuJiang.V1.Application;
using PuJiang.V1.Persistence;
using Xunit;
namespace PuJiang.Tests;
public sealed class V1TiaoTests
{
    [Fact]
    public async Task Birth_father_is_explained_as_ineligible_for_ordinary_tiao()
    {
        using var db = IsolatedTestDatabase.CreateNew(); var g = Guid.NewGuid(); var l = Guid.NewGuid(); var father = Guid.NewGuid(); var fp = Guid.NewGuid();
        await using (var c = db.OpenContext()) { await c.Database.EnsureCreatedAsync(); c.Genealogies.Add(new(g, "虚构", "冯")); c.Lineages.Add(new(l, g, "虚构")); var p = new Person(father, l, "虚构生父", PersonSex.Male); p.SetGeneration(1); c.People.Add(p); c.Placements.Add(new Placement(fp, l, father)); await c.SaveChangesAsync(); }
        var child = await new ChildApplication(new IsolatedChildStore(db)).ExecuteAsync(new(Guid.NewGuid(), g, l, father, fp, RootNameMode.Named, "虚构子", 0, 2, 1));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new TiaoApplication(new IsolatedTiaoStore(db)).PreviewAsync(g, l, child.PersonId, child.PlacementId, fp));
        Assert.Equal("birth_father", AttachCandidateRejection.Code(error)); Assert.Contains("生父不能作为祧父", error.Message);
    }
    private static async Task<(IsolatedTestDatabase db, Guid g, Guid l, ChildCreated child, ChildCreated descendant, Guid target, Guid targetPlace, TiaoCreated tiao)> SetupBranch()
    {
        var db=IsolatedTestDatabase.CreateNew();var g=Guid.NewGuid();var l=Guid.NewGuid();var father=Guid.NewGuid();var fp=Guid.NewGuid();var target=Guid.NewGuid();var tp=Guid.NewGuid();
        await using(var c=db.OpenContext()){await c.Database.EnsureCreatedAsync();c.Genealogies.Add(new(g,"虚构","冯"));c.Lineages.Add(new(l,g,"虚构"));var p=new Person(father,l,"冯生父",PersonSex.Male);p.SetGeneration(1);var q=new Person(target,l,"冯祧父",PersonSex.Male);q.SetGeneration(1);c.People.AddRange(p,q);c.Placements.AddRange(new Placement(fp,l,father),new Placement(tp,l,target));await c.SaveChangesAsync();}
        var children=new ChildApplication(new IsolatedChildStore(db));var child=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,father,fp,RootNameMode.Named,"冯祧子",0,2,1));var desc=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,RootNameMode.Named,"冯后代",0,3,2));
        await new SpouseApplication(new IsolatedSpouseStore(db)).AddAsync(new(Guid.NewGuid(),g,l,target,tp,RootNameMode.Named,"虚构祧母"));
        var app=new TiaoApplication(new IsolatedTiaoStore(db));var preview=await app.PreviewAsync(g,l,child.PersonId,child.PlacementId,tp);var result=await app.CreateAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,tp,preview.Mothers.Select(x=>x.PersonId).ToArray(),preview.Evidence));
        return(db,g,l,child,desc,target,tp,result);
    }
    [Fact]
    public async Task Detached_source_can_reattach_and_remove_tiao_reference_without_moving_descendants()
    {
        var (db,g,l,child,desc,target,tp,tiao)=await SetupBranch();using var owned=db;var branches=new BranchApplication(new IsolatedBranchStore(db));var order=new ChildOrderApplication(new IsolatedChildOrderStore(db));
        Guid parent;await using(var c=db.OpenContext())parent=(await c.Placements.SingleAsync(x=>x.Id==child.PlacementId)).ParentPlacementId!.Value;
        var rank=await order.ReadAsync(g,l,parent);await branches.DetachAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,parent,rank.Revision,rank.Evidence));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>branches.PreviewAttachAsync(g,l,child.PersonId,child.PlacementId,tp));
        var next=Guid.NewGuid();var nextPlace=Guid.NewGuid();await using(var c=db.OpenContext()){var p=new Person(next,l,"冯新父",PersonSex.Male);p.SetGeneration(2);c.People.Add(p);c.Placements.Add(new Placement(nextPlace,l,next));await c.SaveChangesAsync();}
        var preview=await branches.PreviewAttachAsync(g,l,child.PersonId,child.PlacementId,nextPlace);
        var tiaoApp=new TiaoApplication(new IsolatedTiaoStore(db));var oldInfo=await tiaoApp.ReadAsync(g,l,tiao.PlacementId);Assert.NotNull(oldInfo);await tiaoApp.SetMothersAsync(new(Guid.NewGuid(),g,l,tiao.RelationId,Array.Empty<Guid>(),oldInfo.Evidence));
        var stale=new AttachBranch(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,nextPlace,preview.Evidence);await Assert.ThrowsAsync<InvalidOperationException>(()=>branches.AttachAsync(stale));
        preview=await branches.PreviewAttachAsync(g,l,child.PersonId,child.PlacementId,nextPlace);var command=new AttachBranch(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,nextPlace,preview.Evidence);await branches.AttachAsync(command);await branches.AttachAsync(command);
        await using(var c=db.OpenContext()){Assert.True(await c.TiaoSuccessions.AnyAsync(x=>x.Id==tiao.RelationId));Assert.Equal(child.PlacementId,(await c.Placements.SingleAsync(x=>x.Id==desc.PlacementId)).ParentPlacementId);Assert.Equal(3,(await c.People.SingleAsync(x=>x.Id==child.PersonId)).ExplicitGeneration);Assert.True(await c.BiologicalParents.AnyAsync(x=>x.ChildId==child.PersonId && x.ParentId==next));}
        var deletion=await branches.PreviewDeleteAsync(g,l,child.PersonId,tiao.PlacementId);Assert.Contains("仅删除此祧位",deletion.HeirNotice);var remove=new DeleteBranch(Guid.NewGuid(),g,l,child.PersonId,tiao.PlacementId,deletion.Evidence);await branches.DeleteAsync(remove);await branches.DeleteAsync(remove);
        await using(var c=db.OpenContext()){Assert.False(await c.TiaoSuccessions.AnyAsync());Assert.True(await c.Placements.AnyAsync(x=>x.Id==child.PlacementId));Assert.True(await c.Placements.AnyAsync(x=>x.Id==desc.PlacementId));Assert.True(await c.People.AnyAsync(x=>x.Id==target));}
    }
    [Fact]
    public async Task Delete_source_removes_tiao_and_branch_atomically_and_preserves_tiao_father()
    {
        var (db,g,l,child,desc,target,tp,tiao)=await SetupBranch();using var owned=db;var branches=new BranchApplication(new IsolatedBranchStore(db));
        var preview=await branches.PreviewDeleteAsync(g,l,child.PersonId,child.PlacementId);Assert.Contains("祧位",preview.HeirNotice);Assert.Contains("冯祧子",preview.People);Assert.Contains("冯后代",preview.People);
        var cmd=new DeleteBranch(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,preview.Evidence);
        await using(var c=db.OpenContext())await c.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailTiaoDelete BEFORE DELETE ON Placements BEGIN SELECT RAISE(ABORT, 'injected'); END");
        await Assert.ThrowsAnyAsync<Exception>(()=>branches.DeleteAsync(cmd));await using(var c=db.OpenContext()){Assert.True(await c.TiaoSuccessions.AnyAsync(x=>x.Id==tiao.RelationId));Assert.True(await c.Placements.AnyAsync(x=>x.Id==child.PlacementId));await c.Database.ExecuteSqlRawAsync("DROP TRIGGER FailTiaoDelete");}
        await branches.DeleteAsync(cmd);await branches.DeleteAsync(cmd);
        await using(var c=db.OpenContext()){Assert.False(await c.TiaoSuccessions.AnyAsync());Assert.False(await c.Placements.AnyAsync(x=>x.Id==tiao.PlacementId || x.Id==child.PlacementId || x.Id==desc.PlacementId));Assert.False(await c.People.AnyAsync(x=>x.Id==child.PersonId));Assert.True(await c.People.AnyAsync(x=>x.Id==target));Assert.True(await c.SpouseUnions.AnyAsync(x=>x.FatherId==target));}
    }
    [Fact]
    public async Task Creation_keeps_descendants_and_selected_mothers_and_adds_later_spouse()
    {
        using var db = IsolatedTestDatabase.CreateNew(); var g = Guid.NewGuid(); var l = Guid.NewGuid(); var father = Guid.NewGuid(); var fp = Guid.NewGuid(); var target = Guid.NewGuid(); var tp = Guid.NewGuid();
        await using (var c = db.OpenContext()) { await c.Database.EnsureCreatedAsync(); c.Genealogies.Add(new(g,"虚构","冯")); c.Lineages.Add(new(l,g,"虚构")); var a = new Person(father,l,"冯生父",PersonSex.Male); a.SetGeneration(1); var b = new Person(target,l,"冯祧父",PersonSex.Male); b.SetGeneration(1); c.People.AddRange(a,b); c.Placements.AddRange(new Placement(fp,l,father),new Placement(tp,l,target)); await c.SaveChangesAsync(); }
        var children = new ChildApplication(new IsolatedChildStore(db)); var child = await children.ExecuteAsync(new(Guid.NewGuid(),g,l,father,fp,RootNameMode.Named,"冯子",0,2,1)); var descendant = await children.ExecuteAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,RootNameMode.Named,"冯孙",0,3,2));
        var spouses = new SpouseApplication(new IsolatedSpouseStore(db)); var a1 = await spouses.AddAsync(new(Guid.NewGuid(),g,l,target,tp,RootNameMode.Named,"虚构甲")); var a2 = await spouses.AddAsync(new(Guid.NewGuid(),g,l,target,tp,RootNameMode.Named,"虚构乙"));
        var app = new TiaoApplication(new IsolatedTiaoStore(db)); var preview = await app.PreviewAsync(g,l,child.PersonId,child.PlacementId,tp); Assert.Equal(2,preview.Mothers.Count); Assert.Equal(1,preview.Descendants);
        var command = new CreateTiao(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,tp,preview.Mothers.Select(x=>x.PersonId).ToArray(),preview.Evidence);
        await using (var c=db.OpenContext()) await c.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailTiao BEFORE INSERT ON TiaoMothers BEGIN SELECT RAISE(ABORT, 'injected'); END");
        await Assert.ThrowsAnyAsync<Exception>(() => app.CreateAsync(command));
        await using (var c=db.OpenContext()) { Assert.Empty(await c.TiaoSuccessions.ToListAsync()); Assert.Equal(1,await c.Placements.CountAsync(x=>x.PersonId==child.PersonId)); await c.Database.ExecuteSqlRawAsync("DROP TRIGGER FailTiao"); }
        var saved = await app.CreateAsync(command); Assert.True((await app.CreateAsync(command)).Replayed);
        var info = await app.ReadAsync(g,l,saved.PlacementId); Assert.NotNull(info); Assert.Equal(2,info.MotherIds.Count); await app.SetMothersAsync(new(Guid.NewGuid(),g,l,saved.RelationId,new[]{a2.PersonId},info.Evidence));
        var a3 = await spouses.AddAsync(new(Guid.NewGuid(),g,l,target,tp,RootNameMode.Named,"虚构丙")); info = await app.ReadAsync(g,l,saved.PlacementId); Assert.NotNull(info); Assert.DoesNotContain(a1.PersonId,info.MotherIds); Assert.Contains(a2.PersonId,info.MotherIds); Assert.Contains(a3.PersonId,info.MotherIds);
        var stale=info; await app.SetMothersAsync(new(Guid.NewGuid(),g,l,saved.RelationId,Array.Empty<Guid>(),info.Evidence));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>app.SetMothersAsync(new(Guid.NewGuid(),g,l,saved.RelationId,new[]{a2.PersonId},stale.Evidence)));
        var a4=await spouses.AddAsync(new(Guid.NewGuid(),g,l,target,tp,RootNameMode.Named,"虚构丁")); info=await app.ReadAsync(g,l,saved.PlacementId); Assert.NotNull(info); Assert.Equal(new[]{a4.PersonId},info.MotherIds);
        await using var check = db.OpenContext(); Assert.Equal(child.PlacementId,(await check.Placements.SingleAsync(x=>x.PersonId==descendant.PersonId)).ParentPlacementId); Assert.True(await check.BiologicalParents.AnyAsync(x=>x.ChildId==child.PersonId && x.ParentId==father));
        var nodes=await children.ReadAsync(g,l); Assert.Contains(nodes,x=>x.PlacementId==saved.PlacementId && x.PositionKind==ChildPositionKind.Tiao);
        var createdFromTiao=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,RootNameMode.Named,"冯新孙",0,3,2,saved.PlacementId));
        Assert.Equal(child.PlacementId,(await check.Placements.AsNoTracking().SingleAsync(x=>x.Id==createdFromTiao.PlacementId)).ParentPlacementId);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>children.ExecuteAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,RootNameMode.Named,"冯无效",0,3,2,Guid.NewGuid())));
        await check.SpouseOrderEntries.Where(x=>x.LineageId==l && x.FatherId==target).ExecuteDeleteAsync();
        var damaged=await app.ReadAsync(g,l,saved.PlacementId); Assert.NotNull(damaged); Assert.Equal(4,damaged.Candidates.Count);
        await app.SetMothersAsync(new(Guid.NewGuid(),g,l,saved.RelationId,new[]{a2.PersonId},damaged.Evidence));
        Assert.Empty(await check.SpouseOrderEntries.Where(x=>x.LineageId==l && x.FatherId==target).ToListAsync());
    }
}
