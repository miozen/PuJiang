using Microsoft.EntityFrameworkCore;
using PuJiang.V1.Persistence;
using PuJiang.V1.Application;
using Xunit;
using ZupuPaiBan.Services;

namespace PuJiang.Tests;

public sealed class V1ExpansionFeasibilityTests
{
    [Fact]
    public async Task New_lineage_default_initialization_rolls_back_on_failure_and_is_idempotent()
    {
        var sample=await IsolatedSample.CreateAsync(); using var db=sample.Database; var g=sample.GenealogyId; var l=sample.LineageId;
        var roots=new FirstRootApplication(new IsolatedFirstRootStore(db)); var children=new ChildApplication(new IsolatedChildStore(db));
        var root=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"冯根",1));
        var child=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,root.PersonId,root.PlacementId,RootNameMode.Named,"冯子",0,2,1));
        var store=new IsolatedExpansionStore(db);
        await using(var c=db.OpenContext()) await c.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailDefaultExpansion BEFORE INSERT ON ExpansionStates BEGIN SELECT RAISE(ABORT, 'injected'); END");
        await Assert.ThrowsAnyAsync<Exception>(()=>store.InitializeNewLineageAsync(g,l,"horizontal"));
        Assert.Equal(0,(await store.ReadAsync(g,l,"horizontal")).Revision); Assert.Empty(await store.ReadCollapsedAsync(g,l,"horizontal"));
        await using(var c=db.OpenContext()) await c.Database.ExecuteSqlRawAsync("DROP TRIGGER FailDefaultExpansion");
        Assert.Equal(root.PlacementId,await store.InitializeNewLineageAsync(g,l,"horizontal"));
        Assert.Equal(1,(await store.ReadAsync(g,l,"horizontal")).Revision); Assert.Contains(child.PlacementId,await store.ReadCollapsedAsync(g,l,"horizontal"));
        Assert.Null(await store.InitializeNewLineageAsync(g,l,"horizontal"));
    }

    [Fact]
    public async Task Isolated_state_receipt_survives_reopen_and_rejects_other_payload()
    {
        var sample = await IsolatedSample.CreateAsync();
        using var database = sample.Database;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(database));
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), sample.GenealogyId, sample.LineageId, RootNameMode.Named, "冯虚构", 1));
        var store = new IsolatedExpansionStore(database);
        var command = new ExpansionCommand(Guid.NewGuid(), sample.GenealogyId, sample.LineageId, "horizontal", new[] { new ExpansionChange(root.PlacementId, true) });
        await store.SaveAsync(command);
        await store.SaveAsync(command);
        Assert.True(await new IsolatedExpansionStore(database).HasReceiptAsync(command));
        Assert.Contains(root.PlacementId, await store.ReadCollapsedAsync(sample.GenealogyId, sample.LineageId, "horizontal"));
        Assert.Empty(await store.ReadCollapsedAsync(sample.GenealogyId, sample.LineageId, "traditional"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.HasReceiptAsync(command with { Changes = new[] { new ExpansionChange(root.PlacementId, false) } }));
        var snapshot = await store.ReadAsync(sample.GenealogyId, sample.LineageId, "horizontal");
        Assert.Equal(1, snapshot.Revision);
        var current = new ExpansionCommand(Guid.NewGuid(), sample.GenealogyId, sample.LineageId, "horizontal", new[] { new ExpansionChange(root.PlacementId, false) }, snapshot.Revision);
        var stale = new ExpansionCommand(Guid.NewGuid(), sample.GenealogyId, sample.LineageId, "horizontal", new[] { new ExpansionChange(root.PlacementId, true) }, snapshot.Revision);
        await store.SaveAsync(current);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(stale));
        Assert.False(await store.HasReceiptAsync(stale));
        Assert.Empty(await store.ReadCollapsedAsync(sample.GenealogyId, sample.LineageId, "horizontal"));
    }

    [Fact]
    public async Task Concurrent_writers_with_same_revision_cannot_both_commit()
    {
        var sample = await IsolatedSample.CreateAsync(); using var database = sample.Database;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(database));
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), sample.GenealogyId, sample.LineageId, RootNameMode.Named, "冯虚构", 1));
        var store = new IsolatedExpansionStore(database);
        var first = new ExpansionCommand(Guid.NewGuid(), sample.GenealogyId, sample.LineageId, "horizontal", new[] { new ExpansionChange(root.PlacementId, true) });
        var second = new ExpansionCommand(Guid.NewGuid(), sample.GenealogyId, sample.LineageId, "horizontal", new[] { new ExpansionChange(root.PlacementId, false) });
        async Task<bool> Attempt(ExpansionCommand command) { try { await store.SaveAsync(command); return true; } catch (Exception error) when (error is InvalidOperationException or Microsoft.Data.Sqlite.SqliteException or DbUpdateException) { return false; } }
        var results = await Task.WhenAll(Task.Run(() => Attempt(first)), Task.Run(() => Attempt(second)));
        Assert.Equal(1, results.Count(x => x));
        Assert.Equal(1, (await store.ReadAsync(sample.GenealogyId, sample.LineageId, "horizontal")).Revision);
        Assert.NotEqual(await store.HasReceiptAsync(first), await store.HasReceiptAsync(second));
    }

    [Fact]
    public async Task Failed_state_write_rolls_back_revision_and_receipt()
    {
        var sample = await IsolatedSample.CreateAsync(); using var database = sample.Database;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(database));
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), sample.GenealogyId, sample.LineageId, RootNameMode.Named, "冯虚构", 1));
        await using (var db = database.OpenContext())
            await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailExpansion BEFORE INSERT ON ExpansionStates BEGIN SELECT RAISE(ABORT, 'injected'); END");
        var store = new IsolatedExpansionStore(database);
        var command = new ExpansionCommand(Guid.NewGuid(), sample.GenealogyId, sample.LineageId, "horizontal", new[] { new ExpansionChange(root.PlacementId, true) });
        await Assert.ThrowsAnyAsync<Exception>(() => store.SaveAsync(command));
        Assert.False(await store.HasReceiptAsync(command));
        var snapshot = await store.ReadAsync(sample.GenealogyId, sample.LineageId, "horizontal");
        Assert.Equal(0, snapshot.Revision);
        Assert.Empty(snapshot.Collapsed);
    }

    [Fact]
    public void Placement_projection_preserves_nested_state_and_rejects_missing_or_cyclic_parent()
    {
        var root = Guid.NewGuid(); var branch = Guid.NewGuid(); var leaf = Guid.NewGuid(); var other = Guid.NewGuid();
        var topology = new V1PlacementProjection(new[] { (root, (Guid?)null), (branch, (Guid?)root), (leaf, (Guid?)branch), (other, (Guid?)root) });
        Assert.Equal(new[] { leaf, branch, root }, topology.PathToRoot(leaf));
        Assert.True(topology.PathEdges(leaf).SetEquals(new[] { leaf, branch }));
        Assert.Empty(topology.PathEdges(root));
        Assert.Equal(new[] { root, branch }, topology.AncestorsToExpand(leaf, false));
        Assert.Equal(new[] { root, branch, leaf }, topology.AncestorsToExpand(leaf, true));
        Assert.True(topology.Visible(new HashSet<Guid> { root, branch }).SetEquals(new[] { root }));
        Assert.True(topology.Visible(new HashSet<Guid> { branch }).SetEquals(new[] { root, branch, other }));
        Assert.Throws<InvalidOperationException>(() => new V1PlacementProjection(new[] { (branch, (Guid?)root) }));
        Assert.Throws<InvalidOperationException>(() => new V1PlacementProjection(new[] { (root, (Guid?)branch), (branch, (Guid?)root) }));
    }

    [Fact]
    public async Task Transaction_receipt_distinguishes_committed_operation_from_equal_state()
    {
        var sample = await IsolatedSample.CreateAsync();
        using var database = sample.Database;
        var first = Guid.NewGuid().ToString("D");
        var absent = Guid.NewGuid().ToString("D");
        await using (var db = database.OpenContext())
        {
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE ProbeState (Id INTEGER PRIMARY KEY, Expanded INTEGER NOT NULL)");
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE ProbeReceipt (OperationId TEXT PRIMARY KEY)");
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("INSERT INTO ProbeState VALUES (1, 1)");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO ProbeReceipt VALUES ({first})");
            await tx.CommitAsync(); // simulate loss of the response after commit
        }
        await using (var db = database.OpenContext())
        {
            var found = await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS Value FROM ProbeReceipt WHERE OperationId = {first}").SingleAsync();
            var notFound = await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS Value FROM ProbeReceipt WHERE OperationId = {absent}").SingleAsync();
            Assert.Equal(1, found);
            Assert.Equal(0, notFound); // the same displayed value is not proof of another operation
        }
        var rolledBack = Guid.NewGuid().ToString("D");
        await using (var db = database.OpenContext())
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO ProbeReceipt VALUES ({rolledBack})");
            await tx.RollbackAsync();
        }
        await using (var db = database.OpenContext())
            Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS Value FROM ProbeReceipt WHERE OperationId = {rolledBack}").SingleAsync());
    }

    [Fact]
    public void Reverse_generation_edge_cannot_use_normal_layout_edge()
    {
        var father = Guid.NewGuid(); var child = Guid.NewGuid();
        var nodes = new[] { new HorizontalLayoutPerson(father, 2, 0, 110, 34), new HorizontalLayoutPerson(child, 1, 0, 110, 34) };
        var edge = new HorizontalLayoutRelationship(Guid.NewGuid(), father, child);
        Assert.Throws<HorizontalLayoutException>(() => HorizontalLineageLayout.Calculate(nodes, new[] { edge }, new HashSet<Guid> { father, child }, true));
        var withoutSpecialEdge = HorizontalLineageLayout.Calculate(nodes, Array.Empty<HorizontalLayoutRelationship>(), new HashSet<Guid> { father, child }, true);
        Assert.Equal(2, withoutSpecialEdge.Nodes.Count); // separate routing is required
    }
}
