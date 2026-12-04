using Microsoft.EntityFrameworkCore;
using PuJiang.Domain;
using PuJiang.V1.Application;
using PuJiang.V1.Persistence;
using Xunit;
namespace PuJiang.Tests;
public sealed class V1PlacementAnnotationTests
{
    [Fact]
    public async Task Recorded_values_preserve_relationship_facts_and_are_bound_to_parent_position()
    {
        var sample=await IsolatedSample.CreateAsync();using var db=sample.Database;var g=sample.GenealogyId;var l=sample.LineageId;
        var roots=new FirstRootApplication(new IsolatedFirstRootStore(db));var children=new ChildApplication(new IsolatedChildStore(db));
        var root=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"虚构父",1));
        var child=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,root.PersonId,root.PlacementId,RootNameMode.Named,"虚构子",0,2,1));
        var store=new IsolatedPlacementAnnotationStore(db);
        Guid fatherRelation; await using(var c=db.OpenContext()) fatherRelation=(await c.BiologicalParents.SingleAsync(x=>x.ChildId==child.PersonId && x.ParentId==root.PersonId)).Id;
        var label=new UpdatePlacementAnnotation(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,"child_label","养子",0,root.PlacementId,fatherRelation);
        await store.SaveAsync(label);await store.SaveAsync(label);Assert.True(await store.HasReceiptAsync(label.OperationId));
        await store.SaveAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,"branch_text","虚构一房",0));
        await store.SaveAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,"heading_text","虚构题行",0));
        var rows=await store.ReadAsync(g,l,child.PersonId,child.PlacementId);Assert.Equal("养子",Assert.Single(rows,x=>x.Key=="child_label").Value);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>store.SaveAsync(label with {OperationId=Guid.NewGuid()}));
        await Assert.ThrowsAsync<ArgumentException>(()=>store.SaveAsync(label with {OperationId=Guid.NewGuid(),Value="无效"}));
        var revision=1L; foreach(var value in IsolatedPlacementAnnotationStore.ChildLabels.Where(x=>x!="养子")) { await store.SaveAsync(label with {OperationId=Guid.NewGuid(),ExpectedRevision=revision++,Value=value}); }
        await using(var c=db.OpenContext()) Assert.True(await c.BiologicalParents.AnyAsync(x=>x.ChildId==child.PersonId&&x.ParentId==root.PersonId));
        var other=Guid.NewGuid();var otherPlace=Guid.NewGuid();var otherRelation=Guid.NewGuid();await using(var c=db.OpenContext()) { var p=new Person(other,l,"虚构新父",PersonSex.Male);p.SetGeneration(1);c.People.Add(p);c.Placements.Add(new Placement(otherPlace,l,other));await c.SaveChangesAsync(); }
        await using(var c=db.OpenContext()) { await c.BiologicalParents.Where(x=>x.Id==fatherRelation).ExecuteDeleteAsync(); c.BiologicalParents.Add(new BiologicalParent(otherRelation,l,child.PersonId,other,ParentRole.Father));var node=await c.Placements.SingleAsync(x=>x.Id==child.PlacementId);node.TransferParent(otherPlace);await c.SaveChangesAsync(); }
        rows=await store.ReadAsync(g,l,child.PersonId,child.PlacementId);Assert.DoesNotContain(rows,x=>x.Key=="child_label");Assert.Contains(rows,x=>x.Key=="branch_text"&&x.Value=="虚构一房");
        await Assert.ThrowsAsync<InvalidOperationException>(()=>store.SaveAsync(label with {OperationId=Guid.NewGuid(),ExpectedRevision=revision}));
        await store.SaveAsync(label with {OperationId=Guid.NewGuid(),ExpectedParentPlacementId=otherPlace,ExpectedRelationId=otherRelation,Value="义子"});
        Assert.Equal("义子",Assert.Single(await store.ReadAsync(g,l,child.PersonId,child.PlacementId),x=>x.Key=="child_label").Value);
        await using(var verify=db.OpenContext()) Assert.True(await verify.BiologicalParents.AnyAsync(x=>x.ChildId==child.PersonId&&x.ParentId==other));
        await using(var c=db.OpenContext()) { await c.BiologicalParents.Where(x=>x.Id==otherRelation).ExecuteDeleteAsync();c.BiologicalParents.Add(new BiologicalParent(Guid.NewGuid(),l,child.PersonId,other,ParentRole.Father));await c.SaveChangesAsync(); }
        Assert.DoesNotContain(await store.ReadAsync(g,l,child.PersonId,child.PlacementId),x=>x.Key=="child_label");
    }
}
