using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using System.Diagnostics;
using System.Security.Cryptography;
using PuJiang.Domain;
using PuJiang.V1.Application;
using PuJiang.V1.Persistence;
using Xunit;

namespace PuJiang.Tests;

[CollectionDefinition("Controlled sample environment", DisableParallelization = true)]
public sealed class ControlledSampleCollection;

[Collection("Controlled sample environment")]
public sealed class ControlledFictionalSamplesTests
{
    [Fact]
    public async Task Detached_birth_reference_can_persist_without_moving_heir_descendants()
    {
        var root = Path.Combine(Path.GetTempPath(), "PuJiang-d045-feasibility-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        var previous = Environment.GetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT"); Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT", root);
        try
        {
            var sample = await ControlledFictionalSamples.CreateAsync(); var g = sample.GenealogyId; var l = sample.LineageId;
            var roots = new FirstRootApplication(new IsolatedFirstRootStore(sample.Database)); var children = new ChildApplication(new IsolatedChildStore(sample.Database));
            var father = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "虚构生父", 1));
            var child = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, father.PersonId, father.PlacementId, RootNameMode.Named, "虚构子", 0, 2, 1));
            var grandson = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, child.PersonId, child.PlacementId, RootNameMode.Named, "虚构后代", 0, 3, 2));
            var heirFather = Guid.NewGuid(); var heirPlace = Guid.NewGuid();
            await using (var c = sample.Database.OpenContext()) { var p = new Person(heirFather, l, "虚构嗣父", PersonSex.Male); p.SetGeneration(1); c.People.Add(p); c.Placements.Add(new Placement(heirPlace, l, heirFather)); await c.SaveChangesAsync(); }
            var succession = new SuccessionApplication(new IsolatedSuccessionStore(sample.Database)); var preview = await succession.PreviewAsync(g, l, child.PersonId, child.PlacementId, heirPlace);
            var created = await succession.CreateAsync(new(Guid.NewGuid(), g, l, child.PersonId, child.PlacementId, heirPlace, preview.Evidence));
            var newFather = Guid.NewGuid(); var newFatherPlace = Guid.NewGuid();
            await using (var c = sample.Database.OpenContext()) { var p = new Person(newFather, l, "虚构新生父", PersonSex.Male); p.SetGeneration(3); c.People.Add(p); c.Placements.Add(new Placement(newFatherPlace, l, newFather)); await c.SaveChangesAsync(); }
            var order = await new ChildOrderApplication(new IsolatedChildOrderStore(sample.Database)).ReadAsync(g, l, father.PlacementId);
            var branches = new BranchApplication(new IsolatedBranchStore(sample.Database));
            await branches.DetachAsync(new(Guid.NewGuid(), g, l, child.PersonId, child.PlacementId, father.PlacementId, order.Revision, order.Evidence, ExpectedBirthReference: true, ExpectedSuccessionId: created.SuccessionId));
            var heirOrder = await new ChildOrderApplication(new IsolatedChildOrderStore(sample.Database)).ReadAsync(g, l, heirPlace);
            await branches.DetachAsync(new(Guid.NewGuid(), g, l, child.PersonId, created.HeirPlacementId, heirPlace, heirOrder.Revision, heirOrder.Evidence));
            var heirReattach = await succession.PreviewAsync(g, l, child.PersonId, created.HeirPlacementId, heirPlace);
            await succession.CreateAsync(new(Guid.NewGuid(), g, l, child.PersonId, created.HeirPlacementId, heirPlace, heirReattach.Evidence));
            var path = sample.Database.DatabasePath; sample.Database.Dispose();
            var reopened = await ControlledFictionalSamples.OpenLatestOrCreateAsync();
            try
            {
                Assert.Equal(path, reopened.Database.DatabasePath);
                await using var c = reopened.Database.OpenContext();
                Assert.Null((await c.Placements.SingleAsync(x => x.Id == child.PlacementId)).ParentPlacementId);
                Assert.Equal(created.HeirPlacementId, (await c.Placements.SingleAsync(x => x.Id == grandson.PlacementId)).ParentPlacementId);
                Assert.True(await c.BiologicalParents.AnyAsync(x => x.ChildId == child.PersonId && x.ParentId == father.PersonId && x.Role == ParentRole.Father));
                var relation = await c.Successions.SingleAsync(x => x.ChildId == child.PersonId);
                Assert.Equal(child.PlacementId, relation.BirthPlacementId); Assert.Equal(created.HeirPlacementId, relation.HeirPlacementId);
                Assert.Empty(await c.Placements.Where(x => x.ParentPlacementId == child.PlacementId).ToListAsync());
                var rootNodes = (await new FirstRootApplication(new IsolatedFirstRootStore(reopened.Database)).ReadAsync(g, l)).Nodes;
                Assert.True(Assert.Single(rootNodes, x => x.PlacementId == child.PlacementId).IsBirthReference);
                var reopenedBranches = new BranchApplication(new IsolatedBranchStore(reopened.Database));
                var attach = await reopenedBranches.PreviewAttachAsync(g, l, child.PersonId, child.PlacementId, newFatherPlace);
                await using (var stale = reopened.Database.OpenContext()) { (await stale.People.SingleAsync(x => x.Id == newFather)).SetGeneration(4); await stale.SaveChangesAsync(); }
                await Assert.ThrowsAsync<InvalidOperationException>(() => reopenedBranches.AttachAsync(new(Guid.NewGuid(), g, l, child.PersonId, child.PlacementId, newFatherPlace, attach.Evidence)));
                await using (var restore = reopened.Database.OpenContext()) { (await restore.People.SingleAsync(x => x.Id == newFather)).SetGeneration(3); await restore.SaveChangesAsync(); }
                attach = await reopenedBranches.PreviewAttachAsync(g, l, child.PersonId, child.PlacementId, newFatherPlace);
                var operation = new AttachBranch(Guid.NewGuid(), g, l, child.PersonId, child.PlacementId, newFatherPlace, attach.Evidence);
                await using (var failure = reopened.Database.OpenContext()) await failure.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailBirthAttach BEFORE INSERT ON ChildOrderReceipts BEGIN SELECT RAISE(ABORT, 'injected'); END");
                await Assert.ThrowsAnyAsync<Exception>(() => reopenedBranches.AttachAsync(operation));
                await using (var rollback = reopened.Database.OpenContext())
                {
                    Assert.Null((await rollback.Placements.SingleAsync(x => x.Id == child.PlacementId)).ParentPlacementId);
                    Assert.Equal(father.PersonId, (await rollback.BiologicalParents.SingleAsync(x => x.ChildId == child.PersonId && x.Role == ParentRole.Father)).ParentId);
                    Assert.Equal(2, (await rollback.People.SingleAsync(x => x.Id == child.PersonId)).ExplicitGeneration);
                    await rollback.Database.ExecuteSqlRawAsync("DROP TRIGGER FailBirthAttach");
                }
                await reopenedBranches.AttachAsync(operation); await reopenedBranches.AttachAsync(operation);
                await using var after = reopened.Database.OpenContext();
                Assert.Equal(newFatherPlace, (await after.Placements.SingleAsync(x => x.Id == child.PlacementId)).ParentPlacementId);
                Assert.Equal(created.HeirPlacementId, (await after.Placements.SingleAsync(x => x.Id == grandson.PlacementId)).ParentPlacementId);
                Assert.Equal(newFather, (await after.BiologicalParents.SingleAsync(x => x.ChildId == child.PersonId && x.Role == ParentRole.Father)).ParentId);
                Assert.Equal(4, (await after.People.SingleAsync(x => x.Id == child.PersonId)).ExplicitGeneration);
                Assert.Equal(5, (await after.People.SingleAsync(x => x.Id == grandson.PersonId)).ExplicitGeneration);
                Assert.Equal("虚构新生父", (await new SuccessionApplication(new IsolatedSuccessionStore(reopened.Database)).ReadAsync(g, l, created.HeirPlacementId))!.BirthFatherName);
            }
            finally { reopened.Database.Dispose(); }
            var reopenedAfterAttach = await ControlledFictionalSamples.OpenLatestOrCreateAsync();
            try
            {
                Assert.Equal(path, reopenedAfterAttach.Database.DatabasePath);
                var projected = await new ChildApplication(new IsolatedChildStore(reopenedAfterAttach.Database)).ReadAsync(g, l);
                Assert.Contains(projected, x => x.PlacementId == child.PlacementId && x.ParentPlacementId == newFatherPlace && x.PositionKind == ChildPositionKind.BirthReference);
                Assert.Contains(projected, x => x.PlacementId == grandson.PlacementId && x.ParentPlacementId == created.HeirPlacementId);
                Assert.Equal("虚构新生父", (await new SuccessionApplication(new IsolatedSuccessionStore(reopenedAfterAttach.Database)).ReadAsync(g, l, created.HeirPlacementId))!.BirthFatherName);
            }
            finally { reopenedAfterAttach.Database.Dispose(); }
        }
        finally { Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT", previous); }
    }

    [Fact]
    public async Task Detached_tiao_branch_remains_attachable_after_file_reopen()
    {
        var root=Path.Combine(Path.GetTempPath(),"PuJiang-tiao-reopen-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);var previous=Environment.GetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT");Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT",root);
        try
        {
            var sample=await ControlledFictionalSamples.CreateAsync();var g=sample.GenealogyId;var l=sample.LineageId;var roots=new FirstRootApplication(new IsolatedFirstRootStore(sample.Database));var children=new ChildApplication(new IsolatedChildStore(sample.Database));
            var father=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"冯生父",1));var child=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,father.PersonId,father.PlacementId,RootNameMode.Named,"冯祧子",0,2,1));var target=Guid.NewGuid();var tp=Guid.NewGuid();var next=Guid.NewGuid();var np=Guid.NewGuid();
            await using(var c=sample.Database.OpenContext()){var a=new Person(target,l,"冯祧父",PersonSex.Male);a.SetGeneration(1);var b=new Person(next,l,"冯新父",PersonSex.Male);b.SetGeneration(1);c.People.AddRange(a,b);c.Placements.AddRange(new Placement(tp,l,target),new Placement(np,l,next));await c.SaveChangesAsync();}
            var tiao=new TiaoApplication(new IsolatedTiaoStore(sample.Database));var preview=await tiao.PreviewAsync(g,l,child.PersonId,child.PlacementId,tp);var created=await tiao.CreateAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,tp,Array.Empty<Guid>(),preview.Evidence));
            var rank=await new ChildOrderApplication(new IsolatedChildOrderStore(sample.Database)).ReadAsync(g,l,father.PlacementId);await new BranchApplication(new IsolatedBranchStore(sample.Database)).DetachAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,father.PlacementId,rank.Revision,rank.Evidence));
            var path=sample.Database.DatabasePath;sample.Database.Dispose();var reopened=await ControlledFictionalSamples.OpenLatestOrCreateAsync();try{Assert.Equal(path,reopened.Database.DatabasePath);var branches=new BranchApplication(new IsolatedBranchStore(reopened.Database));var attach=await branches.PreviewAttachAsync(g,l,child.PersonId,child.PlacementId,np);await branches.AttachAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,np,attach.Evidence));var reread=await new TiaoApplication(new IsolatedTiaoStore(reopened.Database)).ReadAsync(g,l,created.PlacementId);Assert.NotNull(reread);Assert.Equal(child.PersonId,reread.ChildId);Assert.Equal(child.PlacementId,reread.SourcePlacementId);Assert.Equal("冯新父",reread.BirthFatherName);}finally{reopened.Database.Dispose();}
        }
        finally{Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT",previous);}
    }
    [Fact]
    public async Task Deleted_heir_branch_stays_deleted_after_controlled_file_reopen()
    {
        var root=Path.Combine(Path.GetTempPath(),"PuJiang-heir-delete-reopen-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);var previous=Environment.GetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT");Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT",root);
        try{var sample=await ControlledFictionalSamples.CreateAsync();var g=sample.GenealogyId;var l=sample.LineageId;var roots=new FirstRootApplication(new IsolatedFirstRootStore(sample.Database));var children=new ChildApplication(new IsolatedChildStore(sample.Database));var father=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"虚构生父",1));var child=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,father.PersonId,father.PlacementId,RootNameMode.Named,"虚构嗣子",0,2,1));var target=Guid.NewGuid();var targetPlace=Guid.NewGuid();await using(var c=sample.Database.OpenContext()){var p=new Person(target,l,"虚构嗣父",PersonSex.Male);p.SetGeneration(1);c.People.Add(p);c.Placements.Add(new Placement(targetPlace,l,target));await c.SaveChangesAsync();}var succession=new SuccessionApplication(new IsolatedSuccessionStore(sample.Database));var preview=await succession.PreviewAsync(g,l,child.PersonId,child.PlacementId,targetPlace);var heir=await succession.CreateAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,targetPlace,preview.Evidence));var branches=new BranchApplication(new IsolatedBranchStore(sample.Database));var deletion=await branches.PreviewDeleteAsync(g,l,child.PersonId,heir.HeirPlacementId);await branches.DeleteAsync(new(Guid.NewGuid(),g,l,child.PersonId,heir.HeirPlacementId,deletion.Evidence));var path=sample.Database.DatabasePath;sample.Database.Dispose();var reopened=await ControlledFictionalSamples.OpenLatestOrCreateAsync();try{Assert.Equal(path,reopened.Database.DatabasePath);await using var c=reopened.Database.OpenContext();Assert.True(await c.Placements.AnyAsync(x=>x.Id==child.PlacementId));Assert.False(await c.Placements.AnyAsync(x=>x.Id==heir.HeirPlacementId));Assert.Empty(await c.Successions.ToListAsync());Assert.True(await c.BiologicalParents.AnyAsync(x=>x.ChildId==child.PersonId && x.ParentId==father.PersonId));}finally{reopened.Database.Dispose();}}
        finally{Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT",previous);}
    }
    [Fact]
    public async Task Succession_survives_controlled_file_close_and_reopen()
    {
        var root=Path.Combine(Path.GetTempPath(),"PuJiang-succession-reopen-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        var previous=Environment.GetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT");Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT",root);
        try
        {
            var sample=await ControlledFictionalSamples.CreateAsync();var g=sample.GenealogyId;var l=sample.LineageId;
            var roots=new FirstRootApplication(new IsolatedFirstRootStore(sample.Database));var children=new ChildApplication(new IsolatedChildStore(sample.Database));
            var father=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"虚构生父",1));
            var child=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,father.PersonId,father.PlacementId,RootNameMode.Named,"虚构嗣子",0,2,1));
            var target=Guid.NewGuid();var targetPlace=Guid.NewGuid();await using(var c=sample.Database.OpenContext()){var p=new Person(target,l,"虚构嗣父",PersonSex.Male);p.SetGeneration(1);c.People.Add(p);c.Placements.Add(new Placement(targetPlace,l,target));await c.SaveChangesAsync();}
            var app=new SuccessionApplication(new IsolatedSuccessionStore(sample.Database));var preview=await app.PreviewAsync(g,l,child.PersonId,child.PlacementId,targetPlace);var created=await app.CreateAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,targetPlace,preview.Evidence));
            var path=sample.Database.DatabasePath;sample.Database.Dispose();
            var reopened=await ControlledFictionalSamples.OpenLatestOrCreateAsync();try
            {
                Assert.Equal(path,reopened.Database.DatabasePath);var info=await new SuccessionApplication(new IsolatedSuccessionStore(reopened.Database)).ReadAsync(g,l,created.HeirPlacementId);Assert.NotNull(info);Assert.Equal(child.PersonId,info.ChildId);Assert.Equal(child.PlacementId,info.BirthPlacementId);
                var nodes=await new ChildApplication(new IsolatedChildStore(reopened.Database)).ReadAsync(g,l);Assert.Contains(nodes,x=>x.PlacementId==child.PlacementId && x.PositionKind==ChildPositionKind.BirthReference);Assert.Contains(nodes,x=>x.PlacementId==created.HeirPlacementId && x.PositionKind==ChildPositionKind.Succession);
            }finally{reopened.Database.Dispose();}
        }
        finally{Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT",previous);}
    }
    [Fact]
    public async Task Reopen_reads_the_same_data_and_new_sample_does_not_overwrite_it()
    {
        var root = Path.Combine(Path.GetTempPath(), "PuJiang-controlled-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var previous = Environment.GetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT");
        Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT", root);
        try
        {
            var first = await ControlledFictionalSamples.OpenLatestOrCreateAsync();
            var extra = Guid.NewGuid();
            await using (var db = first.Database.OpenContext()) { db.Lineages.Add(new Lineage(extra, first.GenealogyId, "虚构二谱")); await db.SaveChangesAsync(); }
            var reopened = await ControlledFictionalSamples.OpenLatestOrCreateAsync();
            Assert.Equal(first.Database.DatabasePath, reopened.Database.DatabasePath);
            Assert.Equal(first.GenealogyId, reopened.GenealogyId);
            await using (var db = reopened.Database.OpenContext()) Assert.True(await db.Lineages.AnyAsync(x => x.Id == extra));
            var second = await ControlledFictionalSamples.CreateAsync();
            Assert.NotEqual(first.Database.DatabasePath, second.Database.DatabasePath);
            Assert.Equal(second.GenealogyId, (await ControlledFictionalSamples.OpenLatestOrCreateAsync()).GenealogyId);
            await using var original = first.Database.OpenContext(); Assert.True(await original.Lineages.AnyAsync(x => x.Id == extra));
        }
        finally { Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT", previous); }
    }

    [Fact]
    public async Task Missing_or_invalid_sample_is_not_replaced()
    {
        var root = Path.Combine(Path.GetTempPath(), "PuJiang-controlled-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        var previous = Environment.GetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT"); Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT", root);
        try
        {
            var sample = await ControlledFictionalSamples.CreateAsync();
            var pointer = Path.Combine(root, "V1FictionalSamples", "latest.json"); var before = await File.ReadAllTextAsync(pointer);
            sample.Database.Dispose();
            File.Move(sample.Database.DatabasePath, sample.Database.DatabasePath + ".held");
            await Assert.ThrowsAsync<FileNotFoundException>(() => ControlledFictionalSamples.OpenLatestOrCreateAsync());
            Assert.Equal(before, await File.ReadAllTextAsync(pointer)); Assert.False(File.Exists(sample.Database.DatabasePath));
            File.Move(sample.Database.DatabasePath + ".held", sample.Database.DatabasePath);
            await File.WriteAllTextAsync(pointer, "{\"Version\":99}");
            await Assert.ThrowsAsync<InvalidDataException>(() => ControlledFictionalSamples.OpenLatestOrCreateAsync());
            Assert.True(File.Exists(sample.Database.DatabasePath));
        }
        finally { Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT", previous); }
    }

    [Fact]
    public async Task Active_sample_pins_database_and_directory_against_replacement()
    {
        var root = Path.Combine(Path.GetTempPath(), "PuJiang-controlled-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        var previous = Environment.GetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT"); Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT", root);
        try
        {
            var sample = await ControlledFictionalSamples.CreateAsync();
            var directory = Path.Combine(root, "V1FictionalSamples");
            Assert.Throws<IOException>(() => File.Move(sample.Database.DatabasePath, sample.Database.DatabasePath + ".moved"));
            Assert.Throws<IOException>(() => Directory.Move(directory, directory + ".moved"));
            await using (var db = sample.Database.OpenContext()) Assert.True(await db.Genealogies.AnyAsync(x => x.Id == sample.GenealogyId));
            sample.Database.Dispose();
            File.Move(sample.Database.DatabasePath, sample.Database.DatabasePath + ".moved");
            File.Move(sample.Database.DatabasePath + ".moved", sample.Database.DatabasePath);
        }
        finally { Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT", previous); }
    }

    [Fact]
    public async Task Requires_explicit_absolute_nonproduction_root()
    {
        var previous = Environment.GetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT");
        try
        {
            Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT", null);
            await Assert.ThrowsAsync<InvalidOperationException>(() => ControlledFictionalSamples.OpenLatestOrCreateAsync());
            Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT", "relative");
            await Assert.ThrowsAsync<InvalidOperationException>(() => ControlledFictionalSamples.OpenLatestOrCreateAsync());
            Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PuJiang"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => ControlledFictionalSamples.OpenLatestOrCreateAsync());
        }
        finally { Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT", previous); }
    }

    [Fact]
    public async Task Corrupt_database_and_identity_mismatch_preserve_data_and_pointer()
    {
        var root = Path.Combine(Path.GetTempPath(), "PuJiang-controlled-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        var previous = Environment.GetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT"); Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT", root);
        try
        {
            var sample = await ControlledFictionalSamples.CreateAsync();
            var pointer = Path.Combine(root, "V1FictionalSamples", "latest.json"); var originalPointer = await File.ReadAllBytesAsync(pointer);
            await using (var db = sample.Database.OpenContext())
                await db.Database.ExecuteSqlRawAsync("UPDATE FictionalSampleIdentity SET SampleId = 'invalid'");
            var mismatchHash = SHA256.HashData(await File.ReadAllBytesAsync(sample.Database.DatabasePath));
            await Assert.ThrowsAsync<InvalidDataException>(() => ControlledFictionalSamples.OpenLatestOrCreateAsync());
            Assert.Equal(mismatchHash, SHA256.HashData(await File.ReadAllBytesAsync(sample.Database.DatabasePath)));
            Assert.Equal(originalPointer, await File.ReadAllBytesAsync(pointer));
            var corrupt = System.Text.Encoding.UTF8.GetBytes("fictional corrupt file");
            await File.WriteAllBytesAsync(sample.Database.DatabasePath, corrupt);
            await Assert.ThrowsAsync<SqliteException>(() => ControlledFictionalSamples.OpenLatestOrCreateAsync());
            Assert.Equal(corrupt, await File.ReadAllBytesAsync(sample.Database.DatabasePath));
            Assert.Equal(originalPointer, await File.ReadAllBytesAsync(pointer));
        }
        finally { Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT", previous); }
    }

    [Fact]
    public async Task Junction_sample_directory_is_rejected_without_touching_target()
    {
        var root = Path.Combine(Path.GetTempPath(), "PuJiang-controlled-" + Guid.NewGuid().ToString("N"));
        var target = Path.Combine(Path.GetTempPath(), "PuJiang-junction-target-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root); Directory.CreateDirectory(target);
        var previous = Environment.GetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT"); Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT", root);
        try
        {
            var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add("/d"); start.ArgumentList.Add("/c"); start.ArgumentList.Add("mklink"); start.ArgumentList.Add("/J");
            start.ArgumentList.Add(Path.Combine(root, "V1FictionalSamples")); start.ArgumentList.Add(target);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("无法启动链接测试。");
            await process.WaitForExitAsync(); Assert.True(process.ExitCode == 0, await process.StandardError.ReadToEndAsync());
            await Assert.ThrowsAsync<IOException>(() => ControlledFictionalSamples.OpenLatestOrCreateAsync());
            Assert.Empty(Directory.EnumerateFileSystemEntries(target));
        }
        finally { Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT", previous); }
    }

    [Fact]
    public async Task Hard_linked_sample_is_rejected_and_preserved()
    {
        var root = Path.Combine(Path.GetTempPath(), "PuJiang-controlled-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        var previous = Environment.GetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT"); Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT", root);
        try
        {
            var sample = await ControlledFictionalSamples.CreateAsync();
            var hardLink = Path.Combine(root, "fictional-hardlink.sqlite");
            var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add("/d"); start.ArgumentList.Add("/c"); start.ArgumentList.Add("mklink"); start.ArgumentList.Add("/H");
            start.ArgumentList.Add(hardLink); start.ArgumentList.Add(sample.Database.DatabasePath);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("无法启动硬链接测试。");
            await process.WaitForExitAsync(); Assert.True(process.ExitCode == 0, await process.StandardError.ReadToEndAsync());
            var before = SHA256.HashData(await File.ReadAllBytesAsync(sample.Database.DatabasePath));
            await Assert.ThrowsAsync<IOException>(() => ControlledFictionalSamples.OpenLatestOrCreateAsync());
            Assert.Equal(before, SHA256.HashData(await File.ReadAllBytesAsync(sample.Database.DatabasePath)));
            Assert.True(File.Exists(hardLink)); sample.Database.Dispose();
        }
        finally { Environment.SetEnvironmentVariable("PUJIANG_TEST_DATA_ROOT", previous); }
    }
}
