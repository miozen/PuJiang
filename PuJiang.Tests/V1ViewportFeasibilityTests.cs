using Microsoft.EntityFrameworkCore;
using PuJiang.V1.Persistence;
using ZupuPaiBan.Services;
using Xunit;

namespace PuJiang.Tests;

public sealed class V1ViewportFeasibilityTests
{
    [Fact]
    public async Task Conflict_requires_explicit_retry_and_saves_latest_local_viewport()
    {
        var sample = await IsolatedSample.CreateAsync(); using var db = sample.Database;
        var store = new IsolatedViewportStore(db);
        var first = new V1ViewportSaveCoordinator(store, sample.GenealogyId, sample.LineageId, "horizontal", 0);
        var second = new V1ViewportSaveCoordinator(store, sample.GenealogyId, sample.LineageId, "horizontal", 0);
        first.Capture(1.2, 10, 20); second.Capture(1.4, 30, 40);
        Assert.Equal(ViewportSaveResult.Saved, await first.FlushAsync());
        Assert.Equal(ViewportSaveResult.Conflict, await second.FlushAsync());
        second.Capture(1.6, 50, 60);
        Assert.Equal(ViewportSaveResult.Conflict, await second.FlushAsync());
        Assert.Equal(1.2, (await store.ReadAsync(sample.GenealogyId, sample.LineageId, "horizontal"))!.Scale);
        Assert.Equal(ViewportSaveResult.Saved, await second.FlushAsync(retryConflict: true));
        var state = await store.ReadAsync(sample.GenealogyId, sample.LineageId, "horizontal");
        Assert.Equal(2, state!.Revision); Assert.Equal(1.6, state.Scale); Assert.Equal(50, state.Horizontal); Assert.Equal(60, state.Vertical);
    }

    [Fact]
    public async Task Newer_viewport_is_retained_while_first_receipt_is_unknown()
    {
        var sample = await IsolatedSample.CreateAsync(); using var db = sample.Database;
        var store = new IsolatedViewportStore(db);
        var coordinator = new V1ViewportSaveCoordinator(store, sample.GenealogyId, sample.LineageId, "horizontal", 0);
        coordinator.Capture(1, 10, 20);
        store.AfterCommitForTest = () => { store.AfterCommitForTest = null; coordinator.Capture(1.5, 200, 300); throw new IOException("响应丢失"); };
        store.BeforeReceiptForTest = () => throw new IOException("暂时无法核实");
        Assert.Equal(ViewportSaveResult.Unknown, await coordinator.FlushAsync());
        store.BeforeReceiptForTest = null;
        Assert.Equal(ViewportSaveResult.Saved, await coordinator.FlushAsync());
        var result = await store.ReadAsync(sample.GenealogyId, sample.LineageId, "horizontal");
        Assert.Equal(2, result!.Revision); Assert.Equal(200, result.Horizontal); Assert.Equal(300, result.Vertical);
    }

    [Fact]
    public async Task Competing_viewport_writers_do_not_both_commit_same_revision()
    {
        var sample = await IsolatedSample.CreateAsync(); using var db = sample.Database;
        var store = new IsolatedViewportStore(db);
        var first = new ViewportCommand(Guid.NewGuid(), sample.GenealogyId, sample.LineageId, "horizontal", 0, 1, 100, 0);
        var second = first with { OperationId = Guid.NewGuid(), Horizontal = 200 };
        async Task<bool> Attempt(ViewportCommand c)
        {
            try { await store.SaveAsync(c); return true; }
            catch (Exception e) when (e is InvalidOperationException or Microsoft.Data.Sqlite.SqliteException or DbUpdateException) { return false; }
        }
        var result = await Task.WhenAll(Task.Run(() => Attempt(first)), Task.Run(() => Attempt(second)));
        Assert.Equal(1, result.Count(x => x));
        Assert.NotEqual(await store.HasReceiptAsync(first), await store.HasReceiptAsync(second));
        Assert.Equal(1, (await store.ReadAsync(sample.GenealogyId, sample.LineageId, "horizontal"))!.Revision);
    }

    [Fact]
    public async Task Write_failure_rolls_back_state_and_receipt()
    {
        var sample = await IsolatedSample.CreateAsync(); using var db = sample.Database;
        await using (var c = db.OpenContext()) await c.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailViewport BEFORE INSERT ON ViewportReceipts BEGIN SELECT RAISE(ABORT, 'injected'); END");
        var store = new IsolatedViewportStore(db);
        var command = new ViewportCommand(Guid.NewGuid(), sample.GenealogyId, sample.LineageId, "horizontal", 0, 1.25, 100, 30);
        await Assert.ThrowsAnyAsync<Exception>(() => store.SaveAsync(command));
        Assert.False(await store.HasReceiptAsync(command));
        Assert.Null(await store.ReadAsync(sample.GenealogyId, sample.LineageId, "horizontal"));
    }

    [Fact]
    public async Task Lost_response_is_verified_by_receipt_and_stale_write_is_rejected()
    {
        var sample = await IsolatedSample.CreateAsync(); using var db = sample.Database;
        var store = new IsolatedViewportStore(db);
        var first = new ViewportCommand(Guid.NewGuid(), sample.GenealogyId, sample.LineageId, "horizontal", 0, 1.5, 100, 80);
        store.AfterCommitForTest = () => throw new IOException("响应丢失");
        await Assert.ThrowsAsync<IOException>(() => store.SaveAsync(first));
        store.AfterCommitForTest = null;
        Assert.True(await store.HasReceiptAsync(first));
        Assert.False(await store.HasReceiptAsync(first with { OperationId = Guid.NewGuid() }));
        await store.SaveAsync(first);
        var next = first with { OperationId = Guid.NewGuid(), ExpectedRevision = 1, Horizontal = 200 };
        await store.SaveAsync(next);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(first with { OperationId = Guid.NewGuid() }));
        Assert.Equal(200, (await store.ReadAsync(sample.GenealogyId, sample.LineageId, "horizontal"))!.Horizontal);
        Assert.Null(await store.ReadAsync(sample.GenealogyId, sample.LineageId, "traditional"));
    }

    [Fact]
    public async Task Corrupt_configuration_is_preserved_and_not_overwritten()
    {
        var sample = await IsolatedSample.CreateAsync(); using var db = sample.Database;
        var store = new IsolatedViewportStore(db);
        var cmd = new ViewportCommand(Guid.NewGuid(), sample.GenealogyId, sample.LineageId, "horizontal", 0, 1, 0, 0);
        await store.SaveAsync(cmd);
        await using (var c = db.OpenContext()) await c.Database.ExecuteSqlRawAsync("UPDATE ViewportStates SET Scale = 5");
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ReadAsync(sample.GenealogyId, sample.LineageId, "horizontal"));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(cmd with { OperationId = Guid.NewGuid(), ExpectedRevision = 1 }));
        await using var verify = db.OpenContext();
        Assert.Equal(5d, await verify.Database.SqlQuery<double>($"SELECT Scale AS Value FROM ViewportStates").SingleAsync());
    }
}
