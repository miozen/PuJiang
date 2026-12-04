using PuJiang.V1.Application;
using PuJiang.V1.Persistence;
using Xunit;
namespace PuJiang.Tests;
public sealed class V1MarriageDescriptionTests
{
    [Fact]
    public async Task Description_is_owned_by_union_and_checks_revision_identity_and_retry()
    {
        var sample=await IsolatedSample.CreateAsync(); using var db=sample.Database; var g=sample.GenealogyId; var l=sample.LineageId;
        var roots=new FirstRootApplication(new IsolatedFirstRootStore(db)); var spouseApp=new SpouseApplication(new IsolatedSpouseStore(db));
        var root=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"虚构父",1));
        var spouse=await spouseApp.AddAsync(new(Guid.NewGuid(),g,l,root.PersonId,root.PlacementId,RootNameMode.Named,"虚构配偶"));
        var store=new IsolatedMarriageDescriptionStore(db); var initial=await store.ReadAsync(g,l,root.PersonId,root.PlacementId,spouse.PersonId,spouse.UnionId);
        var value=initial with { Title="继配",Prefix="虚构前缀",Note="虚构备注" };var operation=Guid.NewGuid();
        await store.SaveAsync(operation,g,l,root.PersonId,root.PlacementId,spouse.PersonId,spouse.UnionId,value);
        await store.SaveAsync(operation,g,l,root.PersonId,root.PlacementId,spouse.PersonId,spouse.UnionId,value);
        Assert.True(await store.HasReceiptAsync(operation));
        Assert.Equal(value with { Revision=1 },await store.ReadAsync(g,l,root.PersonId,root.PlacementId,spouse.PersonId,spouse.UnionId));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>store.SaveAsync(Guid.NewGuid(),g,l,root.PersonId,root.PlacementId,spouse.PersonId,spouse.UnionId,value));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>store.ReadAsync(g,l,root.PersonId,root.PlacementId,Guid.NewGuid(),spouse.UnionId));
    }
}
