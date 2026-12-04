using Microsoft.EntityFrameworkCore;
using PuJiang.Domain;
using PuJiang.V1.Application;
using PuJiang.V1.Persistence;
using Xunit;

namespace PuJiang.Tests;

public sealed class V1PersonArchiveTests
{
    [Fact]
    public async Task Merging_legacy_aliases_is_atomic_and_keeps_original_records()
    {
        using var db=IsolatedTestDatabase.CreateNew();var g=Guid.NewGuid();var l=Guid.NewGuid();var person=Guid.NewGuid();var place=Guid.NewGuid();
        await using(var c=db.OpenContext()){await c.Database.EnsureCreatedAsync();c.Genealogies.Add(new(g,"虚构","林"));c.Lineages.Add(new(l,g,"虚构"));var p=new Person(person,l,"虚构人物",PersonSex.Male);p.SetGeneration(1);c.People.Add(p);c.Placements.Add(new Placement(place,l,person));await c.SaveChangesAsync();}
        var app=new PersonArchiveApplication(new IsolatedPersonArchiveStore(db));
        await app.UpdateAsync(new(Guid.NewGuid(),g,l,person,place,"other_aliases","旧别名",0));await app.UpdateAsync(new(Guid.NewGuid(),g,l,person,place,"courtesy_name","虚构字",0));
        var revisions=new Dictionary<string,long>{{"courtesy_name",1},{"art_name",0},{"taboo_name",0},{"posthumous_name",0},{"childhood_name",0}};
        var cmd=new UpdatePersonAliases(Guid.NewGuid(),g,l,person,place,"旧别名\n字：虚构字\n新别名",1,false,revisions);
        await using(var c=db.OpenContext())await c.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailAliases BEFORE INSERT ON PersonArchiveReceipts BEGIN SELECT RAISE(ABORT, 'injected'); END");
        await Assert.ThrowsAnyAsync<Exception>(()=>app.UpdateAliasesAsync(cmd));var before=await app.ReadAsync(g,l,person,place);Assert.False(Assert.Single(before,x=>x.Key=="other_aliases").LegacyAliasesMerged);
        await using(var c=db.OpenContext())await c.Database.ExecuteSqlRawAsync("DROP TRIGGER FailAliases");
        var stale=new Dictionary<string,long>(revisions);stale["art_name"]=1;
        await Assert.ThrowsAsync<InvalidOperationException>(()=>app.UpdateAliasesAsync(cmd with {OperationId=Guid.NewGuid(),LegacyRevisions=stale}));
        await app.UpdateAliasesAsync(cmd);await app.UpdateAliasesAsync(cmd);Assert.True(await app.HasReceiptAsync(cmd.OperationId));
        var rows=await app.ReadAsync(g,l,person,place);Assert.True(Assert.Single(rows,x=>x.Key=="other_aliases").LegacyAliasesMerged);Assert.Equal("虚构字",Assert.Single(rows,x=>x.Key=="courtesy_name").Value);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>app.UpdateAliasesAsync(cmd with { OperationId=Guid.NewGuid() }));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>app.UpdateAsync(new(Guid.NewGuid(),g,l,person,place,"courtesy_name","覆盖",1)));
    }
    [Fact]
    public async Task Unified_name_updates_person_and_fields_atomically_and_detects_conflicts()
    {
        using var db=IsolatedTestDatabase.CreateNew();var g=Guid.NewGuid();var l=Guid.NewGuid();var person=Guid.NewGuid();var place=Guid.NewGuid();
        await using(var c=db.OpenContext()){await c.Database.EnsureCreatedAsync();c.Genealogies.Add(new(g,"虚构","林"));c.Lineages.Add(new(l,g,"虚构"));var p=new Person(person,l,"原姓名",PersonSex.Male);p.SetGeneration(1);c.People.Add(p);c.Placements.Add(new Placement(place,l,person));await c.SaveChangesAsync();}
        var app=new PersonArchiveApplication(new IsolatedPersonArchiveStore(db));
        var cmd=new UpdatePersonName(Guid.NewGuid(),g,l,person,place,"林","景山","原姓名",0,0);
        await using(var c=db.OpenContext())await c.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailNameReceipt BEFORE INSERT ON PersonArchiveReceipts BEGIN SELECT RAISE(ABORT, 'injected'); END");
        await Assert.ThrowsAnyAsync<Exception>(()=>app.UpdateNameAsync(cmd));
        await using(var c=db.OpenContext()){Assert.Equal("原姓名",(await c.People.SingleAsync()).Name);Assert.Empty(await c.PersonArchiveEntries.ToListAsync());await c.Database.ExecuteSqlRawAsync("DROP TRIGGER FailNameReceipt");}
        await app.UpdateNameAsync(cmd);await app.UpdateNameAsync(cmd);Assert.True(await app.HasReceiptAsync(cmd.OperationId));
        await using(var c=db.OpenContext())Assert.Equal("林景山",(await c.People.SingleAsync()).Name);
        var rows=await app.ReadAsync(g,l,person,place);Assert.Equal("林",Assert.Single(rows,x=>x.Key=="recorded_surname").Value);Assert.Equal("景山",Assert.Single(rows,x=>x.Key=="genealogy_name").Value);
        var profiles=new PersonProfileApplication(new IsolatedPersonProfileStore(db));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>profiles.UpdateAsync(new(Guid.NewGuid(),g,l,person,place,"其他姓名",PersonSex.Male,"林景山",PersonSex.Male)));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>app.UpdateNameAsync(cmd with { OperationId=Guid.NewGuid(), ExpectedName="原姓名", SurnameRevision=1, GenealogyNameRevision=1 }));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>app.UpdateNameAsync(cmd with { Surname="陈" }));
    }
    [Fact]
    public async Task Per_field_updates_preserve_original_text_identity_and_detect_stale_retries()
    {
        using var db = IsolatedTestDatabase.CreateNew(); var g = Guid.NewGuid(); var l = Guid.NewGuid(); var father = Guid.NewGuid(); var fp = Guid.NewGuid();
        await using (var c = db.OpenContext()) { await c.Database.EnsureCreatedAsync(); c.Genealogies.Add(new(g, "虚构", "冯")); c.Lineages.Add(new(l, g, "虚构")); var p = new Person(father, l, "虚构父", PersonSex.Male); p.SetGeneration(1); c.People.Add(p); c.Placements.Add(new Placement(fp,l,father)); await c.SaveChangesAsync(); }
        var child = await new ChildApplication(new IsolatedChildStore(db)).ExecuteAsync(new(Guid.NewGuid(),g,l,father,fp,RootNameMode.Named,"虚构子",0,2,1));
        var app = new PersonArchiveApplication(new IsolatedPersonArchiveStore(db));
        var birth = new UpdatePersonArchiveField(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,"birth_time","农历某年\n原文 ",0);
        await app.UpdateAsync(birth); await app.UpdateAsync(birth); Assert.True(await app.HasReceiptAsync(birth.OperationId));
        var life = new UpdatePersonArchiveField(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,"biography","第一行\n第二行",0);
        await app.UpdateAsync(life);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>app.UpdateAsync(birth with { OperationId=Guid.NewGuid(), Value="被覆盖" }));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>app.UpdateAsync(birth with { Value="不同输入" }));
        var read=await app.ReadAsync(g,l,child.PersonId,child.PlacementId);
        Assert.Equal("农历某年\n原文 ",Assert.Single(read,x=>x.Key=="birth_time").Value);
        Assert.Equal("第一行\n第二行",Assert.Single(read,x=>x.Key=="biography").Value);
        await app.UpdateAsync(birth with { OperationId=Guid.NewGuid(), Value="", ExpectedRevision=1 });
        Assert.Equal("",Assert.Single(await app.ReadAsync(g,l,child.PersonId,child.PlacementId),x=>x.Key=="birth_time").Value);
        await using var verify=db.OpenContext(); Assert.True(await verify.BiologicalParents.AnyAsync(x=>x.ChildId==child.PersonId && x.ParentId==father));
    }
    [Fact]
    public async Task Archive_is_shared_by_person_locations_isolated_by_lineage_and_rolls_back_on_receipt_failure()
    {
        using var db = IsolatedTestDatabase.CreateNew(); var g=Guid.NewGuid(); var l=Guid.NewGuid(); var other=Guid.NewGuid(); var person=Guid.NewGuid(); var p1=Guid.NewGuid(); var p2=Guid.NewGuid();
        await using (var c=db.OpenContext())
        {
            await c.Database.EnsureCreatedAsync(); c.Genealogies.Add(new(g,"虚构","冯")); c.Lineages.AddRange(new Lineage(l,g,"甲"),new Lineage(other,g,"乙"));
            var a=new Person(person,l,"同名",PersonSex.Male); a.SetGeneration(1); var b=new Person(Guid.NewGuid(),other,"同名",PersonSex.Male); b.SetGeneration(1);
            c.People.AddRange(a,b); c.Placements.AddRange(new Placement(p1,l,person),new Placement(p2,l,person),new Placement(Guid.NewGuid(),other,b.Id)); await c.SaveChangesAsync();
        }
        var app=new PersonArchiveApplication(new IsolatedPersonArchiveStore(db));
        var first=new UpdatePersonArchiveField(Guid.NewGuid(),g,l,person,p1,"birth_place","虚构地点",0); await app.UpdateAsync(first);
        Assert.Equal("虚构地点", Assert.Single(await app.ReadAsync(g,l,person,p2)).Value);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>app.ReadAsync(g,other,person,p2));
        await using(var c=db.OpenContext()) await c.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailArchiveReceipt BEFORE INSERT ON PersonArchiveReceipts BEGIN SELECT RAISE(ABORT, 'injected'); END");
        var failed=new UpdatePersonArchiveField(Guid.NewGuid(),g,l,person,p2,"biography","不能部分提交",0);
        await Assert.ThrowsAnyAsync<Exception>(()=>app.UpdateAsync(failed));
        Assert.False(await app.HasReceiptAsync(failed.OperationId)); Assert.DoesNotContain(await app.ReadAsync(g,l,person,p1), x=>x.Key=="biography");
        await using(var c=db.OpenContext()) await c.Database.ExecuteSqlRawAsync("DROP TRIGGER FailArchiveReceipt");
        await app.UpdateAsync(failed); Assert.Equal("不能部分提交",Assert.Single(await app.ReadAsync(g,l,person,p1),x=>x.Key=="biography").Value);
    }

    [Fact]
    public async Task Portrait_copy_is_owned_by_isolated_sample_and_invalid_references_are_rejected()
    {
        using var db=IsolatedTestDatabase.CreateNew(); var store=new IsolatedPortraitStore(db);
        var bytes=new byte[] { 1, 2, 3, 4 }; var token=await store.CopyAsync(bytes);
        Assert.Equal(bytes,await store.ReadAsync(token));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>store.ReadAsync("../outside"));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>store.CopyAsync(Array.Empty<byte>()));
    }
    [Fact]
    public async Task Every_archive_field_round_trips_and_legacy_visibility_is_ignored()
    {
        using var db=IsolatedTestDatabase.CreateNew(); var g=Guid.NewGuid(); var l=Guid.NewGuid(); var person=Guid.NewGuid(); var place=Guid.NewGuid();
        await using(var c=db.OpenContext()) { await c.Database.EnsureCreatedAsync(); c.Genealogies.Add(new(g,"虚构","冯")); c.Lineages.Add(new(l,g,"虚构")); var p=new Person(person,l,"虚构人物",PersonSex.Male); p.SetGeneration(1); c.People.Add(p); c.Placements.Add(new Placement(place,l,person)); await c.SaveChangesAsync(); }
        var app=new PersonArchiveApplication(new IsolatedPersonArchiveStore(db));
        foreach(var key in PersonArchiveFields.All.Where(x => !PersonArchiveFields.IsNameField(x) && x != "other_aliases"))
        {
            var value = key == "portrait" ? Guid.NewGuid().ToString("N") : "原文："+key+"\n第二行";
            await app.UpdateAsync(new(Guid.NewGuid(),g,l,person,place,key,value,0));
        }
        await app.UpdateAliasesAsync(new(Guid.NewGuid(),g,l,person,place,"原文：other_aliases\n第二行",0,false,new Dictionary<string,long>{{"courtesy_name",1},{"art_name",1},{"taboo_name",1},{"posthumous_name",1},{"childhood_name",1}}));
        await app.UpdateNameAsync(new(Guid.NewGuid(),g,l,person,place,"林","景山","虚构人物",0,0));
        await Assert.ThrowsAsync<ArgumentException>(()=>app.UpdateAsync(new(Guid.NewGuid(),g,l,person,place,"recorded_surname","陈",1)));
        await Assert.ThrowsAsync<ArgumentException>(()=>app.UpdateAsync(new(Guid.NewGuid(),g,l,person,place,"common_name","独立姓名",0)));
        await using(var c=db.OpenContext()) { c.PersonArchiveEntries.Add(new() { LineageId=l, PersonId=person, Key="visibility:birth_time", Value="hide", Revision=1 }); await c.SaveChangesAsync(); }
        var rows=await app.ReadAsync(g,l,person,place); Assert.Equal(PersonArchiveFields.All.Count-1,rows.Count);
        foreach(var key in PersonArchiveFields.All.Where(x=>x!="common_name")) Assert.Contains(rows,x=>x.Key==key);
        Assert.DoesNotContain(rows,x=>x.Key.StartsWith("visibility:"));
        await Assert.ThrowsAsync<ArgumentException>(()=>app.UpdateAsync(new(Guid.NewGuid(),g,l,person,place,"visibility:birth_time","hide",0)));
        await using(var c=db.OpenContext()) Assert.True(await c.PersonArchiveEntries.AnyAsync(x=>x.Key=="visibility:birth_time" && x.Value=="hide"));
    }
}
