using System.Windows.Threading;
using System.Windows;
using System.Windows.Input;
using System.Runtime.InteropServices;
using Microsoft.EntityFrameworkCore;
using PuJiang.Domain;
using PuJiang.V1.Application;
using PuJiang.V1.Persistence;
using Xunit;
using ZupuPaiBan.Data;
using ZupuPaiBan.Views;
using ZupuPaiBan.Services;

namespace PuJiang.Tests;

[Collection("ProcessWorkerExclusive")]
public sealed class V1FirstRootWindowTests
{
    [Fact, Trait("Category", "UI")]
    public async Task Combined_heir_tiao_positions_render_and_birth_reference_offers_tiao_entry()
    {
        var sample = await IsolatedSample.CreateAsync(); using var db = sample.Database; var g = sample.GenealogyId; var l = sample.LineageId;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db)); var children = new ChildApplication(new IsolatedChildStore(db));
        var spouses = new SpouseApplication(new IsolatedSpouseStore(db)); var orders = new ChildOrderApplication(new IsolatedChildOrderStore(db));
        var succession = new SuccessionApplication(new IsolatedSuccessionStore(db)); var tiaoStore = new IsolatedTiaoStore(db); var tiao = new TiaoApplication(tiaoStore);
        var father = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "冯生父", 1));
        var child = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, father.PersonId, father.PlacementId, RootNameMode.Named, "冯子", 0, 2, 1));
        await children.ExecuteAsync(new(Guid.NewGuid(), g, l, child.PersonId, child.PlacementId, RootNameMode.Named, "冯后代", 0, 3, 2));
        var heirFather = Guid.NewGuid(); var heirPlace = Guid.NewGuid(); var tiaoFather = Guid.NewGuid(); var tiaoPlace = Guid.NewGuid();
        await using (var c = db.OpenContext()) { var a = new Person(heirFather, l, "冯嗣父", PersonSex.Male); a.SetGeneration(1); var b = new Person(tiaoFather, l, "冯祧父", PersonSex.Male); b.SetGeneration(1); c.People.AddRange(a, b); c.Placements.AddRange(new Placement(heirPlace, l, heirFather), new Placement(tiaoPlace, l, tiaoFather)); await c.SaveChangesAsync(); }
        var sp = await succession.PreviewAsync(g, l, child.PersonId, child.PlacementId, heirPlace); var heir = await succession.CreateAsync(new(Guid.NewGuid(), g, l, child.PersonId, child.PlacementId, heirPlace, sp.Evidence));
        await RunSta(async () =>
        {
            var w = new V1FirstRootWindow(roots, g, l, "冯", children, spouses, childOrders: orders, branches: new BranchApplication(new IsolatedBranchStore(db)), succession: succession, tiao: tiao, search: new SearchLocationApplication(new IsolatedSearchLocationStore(db)), expansion: new IsolatedExpansionStore(db)); w.Show();
            try
            {
                await w.ReadyForTest;
                var birthCard = w.CanvasForTest.Children.OfType<System.Windows.Controls.Border>().Single(x => x.Tag is ChildNode n && n.PlacementId == child.PlacementId);
                var menu = Assert.IsType<System.Windows.Controls.ContextMenu>(birthCard.ContextMenu);
                Assert.Contains(menu.Items.OfType<System.Windows.Controls.MenuItem>(), x => Equals(x.Header, "挂接为祧子"));
                var preview = await tiao.PreviewAsync(g, l, child.PersonId, child.PlacementId, tiaoPlace);
                tiaoStore.AfterCreateCommitForTest = () => { tiaoStore.AfterCreateCommitForTest = null; throw new IOException("模拟提交后响应丢失"); };
                tiaoStore.BeforeReceiptForTest = () => throw new IOException("模拟暂不能核实");
                await w.SubmitTiaoForTest(new(Guid.NewGuid(), g, l, child.PersonId, child.PlacementId, tiaoPlace, Array.Empty<Guid>(), preview.Evidence));
                Assert.Contains("尚未确认", w.StatusForTest); Assert.False(w.CanCloseForOwner());
                tiaoStore.BeforeReceiptForTest = null; await w.RetryTiaoForTest(); Assert.Contains("已保存", w.StatusForTest);
                TiaoCreated created; await using (var c = db.OpenContext()) { var relation = await c.TiaoSuccessions.SingleAsync(x => x.ChildId == child.PersonId); created = new(relation.Id, relation.TiaoPlacementId, false); }
                await w.ReloadForTest(); await w.SearchForTest("冯子"); Assert.Equal(3, w.SearchResultsForTest.Count);
                Assert.Contains(w.CanvasForTest.Children.OfType<System.Windows.Controls.Border>(), x => x.Tag is ChildNode n && n.PlacementId == created.PlacementId && n.PositionKind == ChildPositionKind.Tiao);
                await w.SelectForTest(child.PersonId, created.PlacementId); Assert.Contains("生父：冯生父", w.FamilyTextForTest);
                Assert.Equal(heir.HeirPlacementId, (await tiao.ReadAsync(g, l, created.PlacementId))!.SourcePlacementId);
                await w.ToggleExpansionForTest(heir.HeirPlacementId); Assert.True(w.CollapsedForTest(heir.HeirPlacementId));
                await w.BeginChildInputForTest(); Assert.False(w.CollapsedForTest(heir.HeirPlacementId)); Assert.Equal(created.PlacementId, w.FocusForTest.Placement); Assert.True(w.DraftAttachedForTest);
                w.SetInputForTest("新后代"); await w.ConfirmForTest();
                var newPlace = Assert.IsType<Guid>(w.FocusForTest.Placement);
                await using var check = db.OpenContext(); Assert.Equal(heir.HeirPlacementId, (await check.Placements.SingleAsync(x => x.Id == newPlace)).ParentPlacementId);
            }
            finally { tiaoStore.AfterCreateCommitForTest = null; tiaoStore.BeforeReceiptForTest = null; if (w.InputForTest is not null) w.CancelForTest(); await w.RetryTiaoForTest(); w.Close(); }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Tiao_position_displays_updated_birth_father_after_reattachment()
    {
        var sample = await IsolatedSample.CreateAsync(); using var db = sample.Database; var g = sample.GenealogyId; var l = sample.LineageId;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db)); var children = new ChildApplication(new IsolatedChildStore(db));
        var spouses = new SpouseApplication(new IsolatedSpouseStore(db)); var profiles = new PersonProfileApplication(new IsolatedPersonProfileStore(db));
        var orders = new ChildOrderApplication(new IsolatedChildOrderStore(db)); var branches = new BranchApplication(new IsolatedBranchStore(db)); var tiao = new TiaoApplication(new IsolatedTiaoStore(db));
        var father=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"冯原生父",1));
        var child=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,father.PersonId,father.PlacementId,RootNameMode.Named,"冯子",0,2,1));
        var tiaoFather=Guid.NewGuid(); var tiaoPlace=Guid.NewGuid(); var newFather=Guid.NewGuid(); var newPlace=Guid.NewGuid();
        await using(var c=db.OpenContext()){var a=new Person(tiaoFather,l,"冯祧父",PersonSex.Male);a.SetGeneration(1);var b=new Person(newFather,l,"冯新生父",PersonSex.Male);b.SetGeneration(1);c.People.AddRange(a,b);c.Placements.AddRange(new Placement(tiaoPlace,l,tiaoFather),new Placement(newPlace,l,newFather));await c.SaveChangesAsync();}
        var tiaoPreview=await tiao.PreviewAsync(g,l,child.PersonId,child.PlacementId,tiaoPlace);
        var created=await tiao.CreateAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,tiaoPlace,Array.Empty<Guid>(),tiaoPreview.Evidence));
        await RunSta(async () =>
        {
            var w=new V1FirstRootWindow(roots,g,l,"冯",children,spouses,profiles,childOrders:orders,branches:branches,tiao:tiao);w.Show();
            try { await w.ReadyForTest; await w.DetachForTest(child.PersonId,child.PlacementId); await w.AttachForTest(child.PersonId,child.PlacementId,newPlace); Assert.Contains("已保存",w.StatusForTest); await w.SelectForTest(child.PersonId,created.PlacementId); Assert.Contains("生父：冯新生父",w.FamilyTextForTest); }
            finally { w.Close(); }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Birth_reference_detach_and_attach_keeps_heir_branch_and_updates_father()
    {
        var sample = await IsolatedSample.CreateAsync(); using var db = sample.Database; var g = sample.GenealogyId; var l = sample.LineageId;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db)); var children = new ChildApplication(new IsolatedChildStore(db));
        var spouse = new SpouseApplication(new IsolatedSpouseStore(db)); var profiles = new PersonProfileApplication(new IsolatedPersonProfileStore(db));
        var orders = new ChildOrderApplication(new IsolatedChildOrderStore(db)); var branchStore = new IsolatedBranchStore(db); var branches = new BranchApplication(branchStore);
        var succession = new SuccessionApplication(new IsolatedSuccessionStore(db));
        var father = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "冯原生父", 1));
        var child = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, father.PersonId, father.PlacementId, RootNameMode.Named, "冯子", 0, 2, 1));
        var grandchild = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, child.PersonId, child.PlacementId, RootNameMode.Named, "冯孙", 0, 3, 2));
        var heirFather = Guid.NewGuid(); var heirPlace = Guid.NewGuid(); var newFather = Guid.NewGuid(); var newPlace = Guid.NewGuid();
        await using (var c = db.OpenContext()) { var a = new Person(heirFather, l, "冯嗣父", PersonSex.Male); a.SetGeneration(1); var b = new Person(newFather, l, "冯新生父", PersonSex.Male); b.SetGeneration(3); c.People.AddRange(a,b); c.Placements.AddRange(new Placement(heirPlace,l,heirFather),new Placement(newPlace,l,newFather)); await c.SaveChangesAsync(); }
        var prev = await succession.PreviewAsync(g,l,child.PersonId,child.PlacementId,heirPlace);
        var heir = await succession.CreateAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,heirPlace,prev.Evidence));
        await RunSta(async () =>
        {
            var w = new V1FirstRootWindow(roots,g,l,"冯",children,spouse,profiles,childOrders:orders,branches:branches,succession:succession,search:new SearchLocationApplication(new IsolatedSearchLocationStore(db))); w.Show();
            try
            {
                await w.ReadyForTest; await w.SearchForTest("冯子"); Assert.Equal(2, w.SearchResultsForTest.Count);
                await w.DetachForTest(child.PersonId,child.PlacementId); Assert.Empty(w.SearchResultsForTest);
                Assert.Contains("已保存",w.StatusForTest);
                var card = w.CanvasForTest.Children.OfType<System.Windows.Controls.Border>().Single(x => x.Tag is RootNode n && n.PlacementId == child.PlacementId && n.IsBirthReference);
                Assert.Contains("出生引用",Assert.IsType<System.Windows.Controls.TextBlock>(card.Child).Text);
                await w.SelectForTest(child.PersonId,child.PlacementId); Assert.False(w.AddChildButtonForTest.IsEnabled);
                var menu = Assert.IsType<System.Windows.Controls.ContextMenu>(card.ContextMenu);
                Assert.Contains(menu.Items.OfType<System.Windows.Controls.MenuItem>(), x => Equals(x.Header,"挂接此分支"));
                Assert.False(menu.Items.OfType<System.Windows.Controls.MenuItem>().Single(x => Equals(x.Header,"添加子女")).IsEnabled);
                await w.SearchForTest("冯子"); Assert.Contains(w.SearchResultsForTest, x => x.PlacementId == child.PlacementId && x.PersonId == child.PersonId);
                branchStore.AfterAttachCommitForTest = () => { branchStore.AfterAttachCommitForTest = null; throw new IOException("响应丢失"); };
                branchStore.BeforeAttachReceiptForTest = () => throw new IOException("暂不能核实");
                await w.AttachForTest(child.PersonId,child.PlacementId,newPlace); Assert.Contains("尚未确认",w.StatusForTest);
                Assert.False(w.CanCloseForOwner()); branchStore.BeforeAttachReceiptForTest = null;
                await w.RetryBranchForTest(); Assert.Contains("已保存",w.StatusForTest); Assert.Empty(w.SearchResultsForTest);
                await w.SelectForTest(child.PersonId,heir.HeirPlacementId); Assert.Contains("生父：冯新生父",w.FamilyTextForTest);
                await using var check=db.OpenContext(); Assert.Equal(5,(await check.People.SingleAsync(x=>x.Id==grandchild.PersonId)).ExplicitGeneration);
            }
            finally { branchStore.AfterAttachCommitForTest = null; branchStore.BeforeAttachReceiptForTest = null; await w.RetryBranchForTest(); w.Close(); }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Tiny_viewport_keeps_selected_card_center_visible_after_reload()
    {
        var sample = await IsolatedSample.CreateAsync(); using var db = sample.Database;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db));
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), sample.GenealogyId, sample.LineageId, RootNameMode.Named, "虚构始祖", 1));
        await RunSta(async () =>
        {
            var w = new V1FirstRootWindow(roots, sample.GenealogyId, sample.LineageId, "虚构"); w.Show();
            try
            {
                await w.ReadyForTest; await w.SelectForTest(root.PersonId, root.PlacementId);
                w.ScrollForTest.Width = 60; w.ScrollForTest.Height = 30; w.SetViewportForTest(2.5, 0); w.UpdateLayout();
                await w.ReloadForTest(); w.UpdateLayout();
                var card = w.CanvasForTest.Children.OfType<System.Windows.Controls.Border>().Single(x => x.Tag is RootNode n && n.PlacementId == root.PlacementId);
                var center = card.TranslatePoint(new Point(card.ActualWidth / 2, card.ActualHeight / 2), w.ScrollForTest);
                Assert.Equal(root.PlacementId, w.FocusForTest.Placement);
                Assert.InRange(center.X, -1, w.ScrollForTest.ViewportWidth + 1);
                Assert.InRange(center.Y, -1, w.ScrollForTest.ViewportHeight + 1);
            }
            finally { w.Close(); }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Heir_placement_remains_selected_and_visible_after_reload_at_scroll_boundary()
    {
        var sample = await IsolatedSample.CreateAsync(); using var db = sample.Database; var g = sample.GenealogyId; var l = sample.LineageId;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db)); var children = new ChildApplication(new IsolatedChildStore(db));
        var father = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "虚构生父", 1));
        var child = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, father.PersonId, father.PlacementId, RootNameMode.Named, "虚构嗣子", 0, 2, 1));
        var target = Guid.NewGuid(); var targetPlace = Guid.NewGuid();
        await using (var c = db.OpenContext()) { var person = new Person(target, l, "虚构嗣父", PersonSex.Male); person.SetGeneration(1); c.People.Add(person); c.Placements.Add(new Placement(targetPlace, l, target)); await c.SaveChangesAsync(); }
        var succession = new SuccessionApplication(new IsolatedSuccessionStore(db));
        var preview = await succession.PreviewAsync(g, l, child.PersonId, child.PlacementId, targetPlace);
        var heir = await succession.CreateAsync(new(Guid.NewGuid(), g, l, child.PersonId, child.PlacementId, targetPlace, preview.Evidence));
        await RunSta(async () =>
        {
            var w = new V1FirstRootWindow(roots, g, l, "虚构", children, succession: succession); w.Show();
            try
            {
                await w.ReadyForTest; await w.SelectForTest(child.PersonId, heir.HeirPlacementId);
                w.SetViewportForTest(2.5, double.MaxValue); w.UpdateLayout(); await w.ReloadForTest(); w.UpdateLayout();
                Assert.Equal((child.PersonId, heir.HeirPlacementId), w.FocusForTest);
                var card = w.CanvasForTest.Children.OfType<System.Windows.Controls.Border>().Single(x => x.Tag is ChildNode n && n.PlacementId == heir.HeirPlacementId);
                var point = card.TranslatePoint(new Point(0, 0), w.ScrollForTest);
                Assert.True(point.X + card.ActualWidth * 2.5 > 0 && point.X < w.ScrollForTest.ViewportWidth);
                Assert.True(point.Y + card.ActualHeight * 2.5 > 0 && point.Y < w.ScrollForTest.ViewportHeight);
            }
            finally { w.Close(); }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Workbench_and_main_exit_refuse_unconfirmed_viewport_and_allow_retry()
    {
        await using var legacy = new TestDatabase(); await legacy.MigrateAsync();
        var sample = await IsolatedSample.CreateAsync(); using var isolatedDb = sample.Database;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(isolatedDb));
        await roots.ExecuteAsync(new(Guid.NewGuid(), sample.GenealogyId, sample.LineageId, RootNameMode.Named, "虚构首节点", 1));
        var options = new DbContextOptionsBuilder<ZupuDbContext>().UseSqlite($"Data Source={legacy.DatabasePath};Pooling=False").Options;
        await RunSta(async () =>
        {
            var coordinator = new TargetContextCoordinator(options);
            var main = new ZupuPaiBan.MainWindow(coordinator, legacy.BackupDirectory); main.Show();
            var workbench = new WorkbenchProfileWindow(coordinator) { Owner = main, IsolatedSampleProvider = () => Task.FromResult(sample) }; workbench.Show();
            await workbench.InitializeForTest(); await workbench.OpenV1SampleForTest();
            var child = Assert.Single(workbench.OwnedWindows.OfType<V1FirstRootWindow>()); await child.ReadyForTest;
            try
            {
                await using (var c = isolatedDb.OpenContext()) await c.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailOwnerViewport BEFORE INSERT ON ViewportReceipts BEGIN SELECT RAISE(ABORT, 'injected'); END");
                child.SetViewportForTest(1.4, 0); child.CaptureViewportForTest(); child.ViewportRetryForTest = _ => false;
                Assert.False(await workbench.PrepareForOwnerExitAsync()); Assert.True(child.IsEnabled);
                Assert.False(await main.PrepareForExitAsync()); Assert.True(child.IsEnabled); Assert.True(child.IsVisible);
                await using (var c = isolatedDb.OpenContext()) await c.Database.ExecuteSqlRawAsync("DROP TRIGGER FailOwnerViewport");
                child.ViewportRetryForTest = _ => true;
                Assert.True(await main.PrepareForExitAsync());
                Assert.Equal(1.4, (await new IsolatedViewportStore(isolatedDb).ReadAsync(sample.GenealogyId, sample.LineageId, "horizontal"))!.Scale, 3);
            }
            finally { child.ViewportRetryForTest = _ => true; main.Close(); }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Unknown_viewport_blocks_direct_close_until_receipt_verified()
    {
        var sample = await IsolatedSample.CreateAsync(); using var db = sample.Database;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db)); var store = new IsolatedViewportStore(db);
        await roots.ExecuteAsync(new(Guid.NewGuid(), sample.GenealogyId, sample.LineageId, RootNameMode.Named, "虚构首节点", 1));
        await RunSta(async () =>
        {
            var w = new V1FirstRootWindow(roots, sample.GenealogyId, sample.LineageId, "虚构", viewport: store); w.Show(); await w.ReadyForTest;
            var closed = new TaskCompletionSource(); w.Closed += (_, _) => closed.TrySetResult();
            try
            {
                w.SetViewportForTest(1.3, 0); w.CaptureViewportForTest();
                store.AfterCommitForTest = () => { store.AfterCommitForTest = null; throw new IOException("响应丢失"); };
                store.BeforeReceiptForTest = () => throw new IOException("暂不能核实");
                w.ViewportRetryForTest = _ => false; w.Close();
                for (var i = 0; i < 100 && !w.IsEnabled; i++) await Task.Delay(10);
                Assert.False(closed.Task.IsCompleted); Assert.True(w.IsEnabled);
                store.BeforeReceiptForTest = null; w.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.Equal(1.3, (await store.ReadAsync(sample.GenealogyId, sample.LineageId, "horizontal"))!.Scale, 3);
            }
            finally { store.AfterCommitForTest = null; store.BeforeReceiptForTest = null; if (!closed.Task.IsCompleted) { w.ViewportRetryForTest = _ => true; w.Close(); await closed.Task.WaitAsync(TimeSpan.FromSeconds(10)); } }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Reload_keeps_selected_card_two_dimensional_anchor_when_space_allows()
    {
        var sample = await IsolatedSample.CreateAsync(); using var db = sample.Database;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db)); var children = new ChildApplication(new IsolatedChildStore(db));
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), sample.GenealogyId, sample.LineageId, RootNameMode.Named, "虚构首节点", 1));
        var child = await children.ExecuteAsync(new(Guid.NewGuid(), sample.GenealogyId, sample.LineageId, root.PersonId, root.PlacementId, RootNameMode.Named, "虚构后代", Generation: 2, ExpectedParentGeneration: 1));
        await using (var c = db.OpenContext()) { (await c.People.SingleAsync(x => x.Id == child.PersonId)).SetGeneration(8); await c.SaveChangesAsync(); }
        await RunSta(async () =>
        {
            var w = new V1FirstRootWindow(roots, sample.GenealogyId, sample.LineageId, "虚构", children); w.Show();
            try
            {
                await w.ReadyForTest; await w.SelectForTest(child.PersonId, child.PlacementId);
                var selected = w.CanvasForTest.Children.OfType<System.Windows.Controls.Border>().Single(x => x.Tag is ChildNode n && n.PlacementId == child.PlacementId);
                w.SetViewportForTest(1.5, System.Windows.Controls.Canvas.GetLeft(selected) * 1.5 - 80); w.UpdateLayout();
                Point Position() => w.CanvasForTest.Children.OfType<System.Windows.Controls.Border>().Single(x => x.Tag is ChildNode n && n.PlacementId == child.PlacementId).TranslatePoint(new Point(0, 0), w.ScrollForTest);
                var before = Position(); await w.ReloadForTest(); w.UpdateLayout(); var after = Position();
                Assert.Equal(child.PlacementId, w.FocusForTest.Placement);
                Assert.InRange(Math.Abs(after.X - before.X), 0, 1); Assert.InRange(Math.Abs(after.Y - before.Y), 0, 1);
            }
            finally { w.Close(); }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Failed_viewport_save_blocks_switch_and_close_until_retry_succeeds()
    {
        var sample = await IsolatedSample.CreateAsync(); using var db = sample.Database;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db));
        var lines = new LineageApplication(new IsolatedLineageStore(db));
        var store = new IsolatedViewportStore(db);
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), sample.GenealogyId, sample.LineageId, RootNameMode.Named, "虚构首节点", 1));
        var other = await lines.CreateAsync(new(Guid.NewGuid(), sample.GenealogyId, "虚构另一谱", "家谱", "虚构地区", "虚构主题", "", ""));
        await using (var c = db.OpenContext()) await c.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailViewportUI BEFORE INSERT ON ViewportReceipts BEGIN SELECT RAISE(ABORT, 'injected'); END");
        await RunSta(async () =>
        {
            var w = new V1FirstRootWindow(roots, sample.GenealogyId, sample.LineageId, "虚构", lineages: lines, viewport: store);
            w.Show(); await w.ReadyForTest;
            try
            {
                await w.SelectForTest(root.PersonId, root.PlacementId);
                w.SetViewportForTest(1.4, 0); w.CaptureViewportForTest();
                var prompts = 0; w.ViewportRetryForTest = _ => { prompts++; return false; };
                await w.SwitchLineageForTest(other);
                Assert.False(w.HomeVisibleForTest); Assert.Equal(root.PlacementId, w.FocusForTest.Placement);
                Assert.False(await w.PrepareViewportForOwnerExitAsync()); Assert.Equal(2, prompts);
                await using (var c = db.OpenContext()) await c.Database.ExecuteSqlRawAsync("DROP TRIGGER FailViewportUI");
                Assert.True(await w.PrepareViewportForOwnerExitAsync());
                Assert.Equal(1.4, (await store.ReadAsync(sample.GenealogyId, sample.LineageId, "horizontal"))!.Scale, 3);
            }
            finally { await using (var c = db.OpenContext()) await c.Database.ExecuteSqlRawAsync("DROP TRIGGER IF EXISTS FailViewportUI"); w.ViewportRetryForTest = _ => true; await w.PrepareViewportForOwnerExitAsync(); w.Close(); }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Viewport_unknown_keeps_window_and_retries_latest_value()
    {
        var sample = await IsolatedSample.CreateAsync(); using var db = sample.Database;
        var store = new IsolatedViewportStore(db); var roots = new FirstRootApplication(new IsolatedFirstRootStore(db));
        await roots.ExecuteAsync(new(Guid.NewGuid(), sample.GenealogyId, sample.LineageId, RootNameMode.Named, "虚构首节点", 1));
        await RunSta(async () =>
        {
            var window = new V1FirstRootWindow(roots, sample.GenealogyId, sample.LineageId, "虚构", viewport: store);
            window.Show(); await window.ReadyForTest;
            try
            {
                window.SetViewportForTest(1.3, 0); window.CaptureViewportForTest();
                store.AfterCommitForTest = () => { store.AfterCommitForTest = null; throw new IOException("响应丢失"); };
                store.BeforeReceiptForTest = () => throw new IOException("核实失败");
                Assert.Equal(ViewportSaveResult.Unknown, await window.FlushViewportForTest());
                Assert.Contains("尚未确认", window.StatusForTest);
                window.SetViewportForTest(1.6, 0); window.CaptureViewportForTest();
                store.BeforeReceiptForTest = null;
                Assert.Equal(ViewportSaveResult.Saved, await window.FlushViewportForTest());
                Assert.Equal(1.6, (await store.ReadAsync(sample.GenealogyId, sample.LineageId, "horizontal"))!.Scale, 3);
            }
            finally { store.AfterCommitForTest = null; store.BeforeReceiptForTest = null; await window.PrepareViewportForOwnerExitAsync(); window.Close(); }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Viewport_is_saved_on_exit_and_restored_in_new_window()
    {
        var sample = await IsolatedSample.CreateAsync(); using var db = sample.Database;
        var store = new IsolatedViewportStore(db);
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db));
        var children = new ChildApplication(new IsolatedChildStore(db));
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), sample.GenealogyId, sample.LineageId, RootNameMode.Named, "虚构首节点", 1));
        var child = await children.ExecuteAsync(new(Guid.NewGuid(), sample.GenealogyId, sample.LineageId, root.PersonId, root.PlacementId, RootNameMode.Named, "虚构后代", Generation: 2, ExpectedParentGeneration: 1));
        await using (var context = db.OpenContext()) { (await context.People.SingleAsync(x => x.Id == child.PersonId)).SetGeneration(15); await context.SaveChangesAsync(); }
        await RunSta(async () =>
        {
            var first = new V1FirstRootWindow(roots, sample.GenealogyId, sample.LineageId, "虚构", children, viewport: store);
            first.Show(); await first.ReadyForTest;
            first.SetViewportForTest(1.5, 174); first.CaptureViewportForTest();
            Assert.True(await first.PrepareViewportForOwnerExitAsync()); first.Close();
            var second = new V1FirstRootWindow(roots, sample.GenealogyId, sample.LineageId, "虚构", children, viewport: store);
            second.Show(); await second.ReadyForTest;
            Assert.Equal(1.5, second.ViewportScaleForTest, 3);
            Assert.Equal(174, second.ScrollForTest.HorizontalOffset, 1);
            Assert.True(await second.PrepareViewportForOwnerExitAsync()); second.Close();
        });
        Assert.Equal(1.5, (await store.ReadAsync(sample.GenealogyId, sample.LineageId, "horizontal"))!.Scale, 3);
    }

    [Fact, Trait("Category", "UI")]
    public async Task Tiao_menu_confirms_multimother_and_keeps_original_descendants()
    {
        var (db,g,l)=await CreateAsync(); using var owned=db;
        var roots=new FirstRootApplication(new IsolatedFirstRootStore(db)); var children=new ChildApplication(new IsolatedChildStore(db)); var spouses=new SpouseApplication(new IsolatedSpouseStore(db));
        var profiles=new PersonProfileApplication(new IsolatedPersonProfileStore(db)); var orders=new ChildOrderApplication(new IsolatedChildOrderStore(db)); var tiao=new TiaoApplication(new IsolatedTiaoStore(db));
        var father=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"冯生父",1)); var child=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,father.PersonId,father.PlacementId,RootNameMode.Named,"冯祧子",0,2,1));
        var target=Guid.NewGuid(); var tp=Guid.NewGuid(); await using(var c=db.OpenContext()){var p=new Person(target,l,"冯祧父",PersonSex.Male);p.SetGeneration(1);c.People.Add(p);c.Placements.Add(new Placement(tp,l,target));await c.SaveChangesAsync();}
        await spouses.AddAsync(new(Guid.NewGuid(),g,l,target,tp,RootNameMode.Named,"虚构祧母"));
        await RunSta(async()=>{var w=new V1FirstRootWindow(roots,g,l,"冯",children,spouses,profiles,childOrders:orders,branches:new BranchApplication(new IsolatedBranchStore(db)),tiao:tiao,search:new SearchLocationApplication(new IsolatedSearchLocationStore(db)));w.Show();try{
            await w.ReadyForTest; await w.SelectForTest(child.PersonId,child.PlacementId);
            var card=w.CanvasForTest.Children.OfType<System.Windows.Controls.Border>().Single(x=>x.Tag is ChildNode n && n.PlacementId==child.PlacementId);
            var item=Assert.IsType<System.Windows.Controls.ContextMenu>(card.ContextMenu).Items.OfType<System.Windows.Controls.MenuItem>().Single(x=>Equals(x.Header,"挂接为祧子"));
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(30)}; bool picked=false,confirmed=false;
            timer.Tick+=(_,_)=>{var picker=w.OwnedWindows.OfType<Window>().FirstOrDefault(x=>x.Title=="选择祧父");if(!picked && picker is not null) picked=ChooseAttachPickerItem(picker,"冯祧父", "冯生父");
                var confirm=w.OwnedWindows.OfType<Window>().FirstOrDefault(x=>x.Title=="确认承祧影响");if(!confirmed && confirm?.Content is System.Windows.Controls.StackPanel q){Assert.True(q.Children.OfType<System.Windows.Controls.CheckBox>().Single().IsChecked);confirmed=true;q.Children.OfType<System.Windows.Controls.StackPanel>().Single().Children.OfType<System.Windows.Controls.Button>().First().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));}};
            timer.Start();try{item.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));for(int i=0;i<1000 && !w.StatusForTest.Contains("已保存");i++)await Task.Delay(10);Assert.True(picked);Assert.True(confirmed);Assert.Contains("已保存",w.StatusForTest);}finally{timer.Stop();}
            Assert.Equal(child.PersonId,w.FocusForTest.Person);Assert.NotEqual(child.PlacementId,w.FocusForTest.Placement);Assert.Contains("祧母：虚构祧母",w.FamilyTextForTest);var tiaoPlace=w.FocusForTest.Placement!.Value;
            w.BeginChildForTest(); Assert.NotNull(w.InputForTest); w.SetInputForTest("后代"); await w.ConfirmForTest(); Assert.Contains("已保存",w.StatusForTest);
            await using(var c=db.OpenContext()){var added=await c.People.SingleAsync(x=>x.Name=="冯后代");Assert.Equal(child.PlacementId,(await c.Placements.SingleAsync(x=>x.PersonId==added.Id)).ParentPlacementId);}
            await w.SelectForTest(child.PersonId,tiaoPlace);var tiaoCard=w.CanvasForTest.Children.OfType<System.Windows.Controls.Border>().Single(x=>x.Tag is ChildNode n && n.PlacementId==tiaoPlace);
            var delete=Assert.IsType<System.Windows.Controls.ContextMenu>(tiaoCard.ContextMenu).Items.OfType<System.Windows.Controls.MenuItem>().Single(x=>Equals(x.Header,"删除祧子关系"));Assert.True(delete.IsEnabled);
            var deleteTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(30)};bool answered=false;deleteTimer.Tick+=(_,_)=>{var dialog=FindWindow(null,"确认删除分支");if(!answered && dialog!=IntPtr.Zero){GetWindowThreadProcessId(dialog,out var pid);if(pid==(uint)Environment.ProcessId){answered=true;PostMessage(dialog,0x0111,(IntPtr)6,IntPtr.Zero);}}};deleteTimer.Start();try{delete.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));for(int i=0;i<1000 && !(answered&&w.StatusForTest.Contains("已保存"));i++)await Task.Delay(10);Assert.True(answered);Assert.Contains("已保存",w.StatusForTest);}finally{deleteTimer.Stop();}
            await using(var c=db.OpenContext()){Assert.False(await c.TiaoSuccessions.AnyAsync());Assert.True(await c.Placements.AnyAsync(x=>x.Id==child.PlacementId));Assert.True(await c.People.AnyAsync(x=>x.Name=="冯后代"));}
        }finally{w.Close();}});
    }
    [Fact, Trait("Category", "UI")]
    public async Task Heir_branch_delete_menu_confirms_and_cancel_preserves_birth()
    {
        var (db,g,l)=await CreateAsync();var roots=new FirstRootApplication(new IsolatedFirstRootStore(db));var children=new ChildApplication(new IsolatedChildStore(db));var spouses=new SpouseApplication(new IsolatedSpouseStore(db));var profiles=new PersonProfileApplication(new IsolatedPersonProfileStore(db));var orders=new ChildOrderApplication(new IsolatedChildOrderStore(db));var branches=new BranchApplication(new IsolatedBranchStore(db));var succession=new SuccessionApplication(new IsolatedSuccessionStore(db));
        var father=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"冯生父",1));var child=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,father.PersonId,father.PlacementId,RootNameMode.Named,"冯嗣子",0,2,1));var target=Guid.NewGuid();var tp=Guid.NewGuid();await using(var c=db.OpenContext()){var p=new Person(target,l,"冯嗣父",PersonSex.Male);p.SetGeneration(1);c.People.Add(p);c.Placements.Add(new Placement(tp,l,target));await c.SaveChangesAsync();}var pre=await succession.PreviewAsync(g,l,child.PersonId,child.PlacementId,tp);var heir=await succession.CreateAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,tp,pre.Evidence));
        await RunSta(async()=>{var w=new V1FirstRootWindow(roots,g,l,"冯",children,spouses,profiles,childOrders:orders,branches:branches,succession:succession);w.Show();try{await w.ReadyForTest;async Task Attempt(bool accept){await w.SelectForTest(child.PersonId,heir.HeirPlacementId);var card=w.CanvasForTest.Children.OfType<System.Windows.Controls.Border>().Single(x=>x.Tag is ChildNode n && n.PlacementId==heir.HeirPlacementId);var item=Assert.IsType<System.Windows.Controls.ContextMenu>(card.ContextMenu).Items.OfType<System.Windows.Controls.MenuItem>().Single(x=>Equals(x.Header,"删除此分支"));Assert.True(item.IsEnabled);bool answered=false;var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(30)};timer.Tick+=(_,_)=>{var dialog=FindWindow(null,"确认删除分支");if(!answered&&dialog!=IntPtr.Zero){GetWindowThreadProcessId(dialog,out var pid);if(pid==(uint)Environment.ProcessId){answered=true;PostMessage(dialog,0x0111,(IntPtr)(accept?6:7),IntPtr.Zero);}}};timer.Start();try{item.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));for(int i=0;i<1000 && !(answered && (accept?w.StatusForTest.Contains("已保存"):w.StatusForTest.Contains("已取消")));i++)await Task.Delay(10);Assert.True(answered);Assert.Contains(accept?"已保存":"已取消",w.StatusForTest);}finally{timer.Stop();}}await Attempt(false);await using(var c=db.OpenContext())Assert.True(await c.Successions.AnyAsync(x=>x.Id==heir.SuccessionId));await Attempt(true);Assert.Contains(w.CanvasForTest.Children.OfType<System.Windows.Controls.Border>(),x=>x.Tag is ChildNode n && n.PlacementId==child.PlacementId);await using(var c=db.OpenContext())Assert.False(await c.Successions.AnyAsync(x=>x.Id==heir.SuccessionId));}finally{w.Close();}});
    }
    [Fact, Trait("Category", "UI")]
    public async Task Succession_detach_menu_retains_focus_and_exposes_reattach_after_reopen()
    {
        var (db,g,l)=await CreateAsync();var roots=new FirstRootApplication(new IsolatedFirstRootStore(db));var children=new ChildApplication(new IsolatedChildStore(db));var spouses=new SpouseApplication(new IsolatedSpouseStore(db));var profiles=new PersonProfileApplication(new IsolatedPersonProfileStore(db));var orders=new ChildOrderApplication(new IsolatedChildOrderStore(db));var branches=new BranchApplication(new IsolatedBranchStore(db));var succession=new SuccessionApplication(new IsolatedSuccessionStore(db));
        var father=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"冯生父",1));var child=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,father.PersonId,father.PlacementId,RootNameMode.Named,"冯嗣子",0,2,1));
        var target=Guid.NewGuid();var tp=Guid.NewGuid();await using(var c=db.OpenContext()){var p=new Person(target,l,"冯嗣父",PersonSex.Male);p.SetGeneration(1);c.People.Add(p);c.Placements.Add(new Placement(tp,l,target));await c.SaveChangesAsync();}
        var wife=await spouses.AddAsync(new(Guid.NewGuid(),g,l,target,tp,RootNameMode.Named,"虚构嗣母"));var preview=await succession.PreviewAsync(g,l,child.PersonId,child.PlacementId,tp);var created=await succession.CreateAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,tp,preview.Evidence));
        for(int pass=0;pass<2;pass++) await RunSta(async()=>{var w=new V1FirstRootWindow(roots,g,l,"冯",children,spouses,profiles,childOrders:orders,branches:branches,succession:succession);w.Show();try{await w.ReadyForTest;await w.SelectForTest(child.PersonId,created.HeirPlacementId);if(pass==0){var card=w.CanvasForTest.Children.OfType<System.Windows.Controls.Border>().Single(x=>x.Tag is ChildNode n && n.PlacementId==created.HeirPlacementId);var menu=Assert.IsType<System.Windows.Controls.ContextMenu>(card.ContextMenu);menu.Items.OfType<System.Windows.Controls.MenuItem>().Single(x=>Equals(x.Header,"拆支")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));for(int i=0;i<500 && !w.StatusForTest.Contains("已保存");i++)await Task.Delay(10);Assert.Contains("已保存",w.StatusForTest);}Assert.Equal((child.PersonId,created.HeirPlacementId),w.FocusForTest);Assert.Contains("保留嗣父：冯嗣父",w.FamilyTextForTest);Assert.Contains("嗣母：虚构嗣母",w.FamilyTextForTest);var root=w.CanvasForTest.Children.OfType<System.Windows.Controls.Border>().Single(x=>x.Tag is RootNode n && n.PlacementId==created.HeirPlacementId);Assert.Contains(Assert.IsType<System.Windows.Controls.ContextMenu>(root.ContextMenu).Items.OfType<System.Windows.Controls.MenuItem>(),x=>Equals(x.Header,"挂接为嗣子"));}finally{w.Close();}});
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? className, string? windowName);
    private static bool ChooseAttachPickerItem(Window picker, string name, string? excludedName = null)
    {
        if (picker.Content is not System.Windows.Controls.DockPanel panel) return false;
        var list = panel.Children.OfType<System.Windows.Controls.ListBox>().Single();
        var item = list.Items.OfType<System.Windows.Controls.ListBoxItem>().FirstOrDefault(x => x.IsEnabled && x.Content is System.Windows.Controls.TextBlock label && label.Text.Contains(name));
        if (item is null) return false;
        if (excludedName is not null) Assert.DoesNotContain(list.Items.OfType<System.Windows.Controls.ListBoxItem>(), x => x.Content is System.Windows.Controls.TextBlock label && label.Text.StartsWith(excludedName, StringComparison.Ordinal));
        list.SelectedItem = item;
        var buttons = panel.Children.OfType<System.Windows.Controls.StackPanel>().Single(x => x.Orientation == System.Windows.Controls.Orientation.Horizontal);
        buttons.Children.OfType<System.Windows.Controls.Button>().Single(x => Equals(x.Tag, "AttachPreview")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        return true;
    }
    private sealed class AttachFaultStore(IsolatedSearchLocationStore inner) : ISearchLocationStore
    {
        public bool FailNext;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<IReadOnlyList<SearchLocation>> SearchAsync(Guid g, Guid l, string query, CancellationToken ct) => inner.SearchAsync(g, l, query, ct);
        public async Task<IReadOnlyList<SearchLocation>> SearchPlacementsAsync(Guid g, Guid l, string? query, CancellationToken ct)
        {
            if (query == "旧词") { Started.TrySetResult(); await Release.Task; return await inner.SearchPlacementsAsync(g, l, query, CancellationToken.None); }
            if (FailNext) { FailNext = false; throw new InvalidOperationException("模拟查询故障"); }
            return await inner.SearchPlacementsAsync(g, l, query, ct);
        }
    }
    [Fact, Trait("Category", "UI")]
    public async Task Attach_picker_retains_query_through_failure_and_discards_late_or_stale_results()
    {
        var (db, g, l) = await CreateAsync(); using var owned = db;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db));
        var source = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "冯来源", 2));
        var target = Guid.NewGuid(); var targetPlace = Guid.NewGuid();
        await using (var c = db.OpenContext()) { var p = new Person(target, l, "冯目标", PersonSex.Male); p.SetGeneration(1); c.People.Add(p); c.Placements.Add(new Placement(targetPlace, l, target)); await c.SaveChangesAsync(); }
        var store = new AttachFaultStore(new IsolatedSearchLocationStore(db)); var branchStore = new IsolatedBranchStore(db); var failPreview = false;
        branchStore.BeforeAttachPreviewForTest = () => { if (failPreview) { failPreview = false; throw new InvalidOperationException("模拟预览故障"); } return Task.CompletedTask; };
        await RunSta(async () =>
        {
            var w = new V1FirstRootWindow(roots, g, l, "冯", new ChildApplication(new IsolatedChildStore(db)), new SpouseApplication(new IsolatedSpouseStore(db)), branches: new BranchApplication(branchStore), search: new SearchLocationApplication(store)); w.Show();
            try
            {
                await w.ReadyForTest; await w.SelectForTest(source.PersonId, source.PlacementId);
                var card = w.CanvasForTest.Children.OfType<System.Windows.Controls.Border>().Single(x => x.Tag is RootNode n && n.PlacementId == source.PlacementId);
                var item = Assert.IsType<System.Windows.Controls.ContextMenu>(card.ContextMenu).Items.OfType<System.Windows.Controls.MenuItem>().Single(x => Equals(x.Header, "挂接此分支"));
                var stage = 0; var busy = false; Exception? failure = null; var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
                timer.Tick += async (_, _) =>
                {
                    if (busy) return;
                    var picker = w.OwnedWindows.OfType<Window>().FirstOrDefault(x => x.Title == "选择新父亲");
                    if (picker?.Content is not System.Windows.Controls.DockPanel panel) return;
                    var top = panel.Children.OfType<System.Windows.Controls.StackPanel>().Single(x => x.Orientation == System.Windows.Controls.Orientation.Vertical);
                    var query = top.Children.OfType<System.Windows.Controls.TextBox>().Single(); var message = top.Children.OfType<System.Windows.Controls.TextBlock>().Last();
                    var list = panel.Children.OfType<System.Windows.Controls.ListBox>().Single();
                    var buttons = panel.Children.OfType<System.Windows.Controls.StackPanel>().Single(x => x.Orientation == System.Windows.Controls.Orientation.Horizontal);
                    var retry = buttons.Children.OfType<System.Windows.Controls.Button>().Single(x => Equals(x.Content, "重新核实"));
                    var confirm = buttons.Children.OfType<System.Windows.Controls.Button>().Single(x => Equals(x.Tag, "AttachPreview"));
                    bool HasEnabledTarget() => list.Items.OfType<System.Windows.Controls.ListBoxItem>().Any(x => x.IsEnabled && x.Content is System.Windows.Controls.TextBlock t && t.Text.Contains("冯目标"));
                    try
                    {
                        if (stage == 0 && HasEnabledTarget()) { query.Text = "旧词"; stage = 1; }
                        else if (stage == 1 && store.Started.Task.IsCompleted) { query.Text = "冯目标"; stage = 2; }
                        else if (stage == 2 && HasEnabledTarget()) { store.Release.TrySetResult(); stage = 3; }
                        else if (stage == 3 && HasEnabledTarget()) { store.FailNext = true; retry.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); stage = 4; }
                        else if (stage == 4 && message.Text.Contains("读取失败")) { Assert.Equal("冯目标", query.Text); Assert.All(list.Items.OfType<System.Windows.Controls.ListBoxItem>(), x => Assert.False(x.IsEnabled)); retry.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); stage = 5; }
                        else if (stage == 5 && HasEnabledTarget()) { Assert.False(confirm.IsEnabled); Assert.Equal("查看挂接影响（请先选择）", confirm.Content); list.SelectedItem = list.Items.OfType<System.Windows.Controls.ListBoxItem>().Single(x => x.IsEnabled); Assert.True(confirm.IsEnabled); Assert.Equal("查看挂接影响", confirm.Content); failPreview = true; confirm.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); stage = 6; }
                        else if (stage == 6 && message.Text.Contains("预览暂无法核实")) { Assert.Equal("冯目标", query.Text); Assert.False(confirm.IsEnabled); retry.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); stage = 7; }
                        else if (stage == 7 && HasEnabledTarget())
                        {
                            busy = true; var targetItem = list.Items.OfType<System.Windows.Controls.ListBoxItem>().Single(x => x.IsEnabled); list.SelectedItem = targetItem;
                            await using (var c = db.OpenContext()) { c.Placements.Remove(await c.Placements.SingleAsync(x => x.Id == targetPlace)); await c.SaveChangesAsync(); }
                            confirm.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); stage = 8; busy = false;
                        }
                        else if (stage == 8 && message.Text.Contains("已变化")) { Assert.Equal("冯目标", query.Text); Assert.False(confirm.IsEnabled); stage = 9; picker.Close(); }
                    }
                    catch (Exception e) { failure = e; busy = false; picker.Close(); }
                };
                timer.Start();
                try { item.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent)); for (var i = 0; i < 1500 && stage != 9 && failure is null; i++) await Task.Delay(10); Assert.Null(failure); Assert.Equal(9, stage); }
                finally { store.Release.TrySetResult(); timer.Stop(); }
            }
            finally { w.Close(); }
        });
        await using var verify = db.OpenContext(); Assert.Null((await verify.Placements.SingleAsync(x => x.Id == source.PlacementId)).ParentPlacementId);
    }
    [Fact, Trait("Category", "UI")]
    public async Task Ordinary_attach_picker_uses_isolated_position_and_cancel_does_not_write()
    {
        var (db, g, l) = await CreateAsync(); using var owned = db;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db));
        var source = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "冯来源", 2));
        var targetPerson = Guid.NewGuid(); var targetPlace = Guid.NewGuid();
        await using (var setup = db.OpenContext()) { var person = new Person(targetPerson, l, "冯目标", PersonSex.Male); person.SetGeneration(1); setup.People.Add(person); setup.Placements.Add(new Placement(targetPlace, l, targetPerson)); await setup.SaveChangesAsync(); }
        var branches = new BranchApplication(new IsolatedBranchStore(db));
        await RunSta(async () =>
        {
            var w = new V1FirstRootWindow(roots, g, l, "冯", new ChildApplication(new IsolatedChildStore(db)), new SpouseApplication(new IsolatedSpouseStore(db)), branches: branches, search: new SearchLocationApplication(new IsolatedSearchLocationStore(db))); w.Show();
            try
            {
                await w.ReadyForTest; await w.SelectForTest(source.PersonId, source.PlacementId);
                var card = w.CanvasForTest.Children.OfType<System.Windows.Controls.Border>().Single(x => x.Tag is RootNode n && n.PlacementId == source.PlacementId);
                var item = Assert.IsType<System.Windows.Controls.ContextMenu>(card.ContextMenu).Items.OfType<System.Windows.Controls.MenuItem>().Single(x => Equals(x.Header, "挂接此分支"));
                bool picked = false, answered = false; var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
                timer.Tick += (_, _) =>
                {
                    var picker = w.OwnedWindows.OfType<Window>().FirstOrDefault(x => x.Title == "选择新父亲");
                    if (!picked && picker is not null) picked = ChooseAttachPickerItem(picker, "冯目标");
                    var dialog = FindWindow(null, "确认挂接影响");
                    if (!answered && dialog != IntPtr.Zero) { GetWindowThreadProcessId(dialog, out var pid); if (pid == (uint)Environment.ProcessId) { answered = true; PostMessage(dialog, 0x0111, (IntPtr)7, IntPtr.Zero); } }
                };
                timer.Start();
                try { item.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent)); for (var i = 0; i < 1000 && !(answered && w.StatusForTest.Contains("已取消")); i++) await Task.Delay(10); Assert.True(picked); Assert.True(answered); Assert.Contains("已取消", w.StatusForTest); }
                finally { timer.Stop(); }
            }
            finally { w.Close(); }
        });
        await using var c = db.OpenContext();
        Assert.Null((await c.Placements.SingleAsync(x => x.Id == source.PlacementId)).ParentPlacementId);
        Assert.True(await c.Placements.AnyAsync(x => x.Id == targetPlace));
    }
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [Fact, Trait("Category", "UI")]
    public async Task Succession_menu_picker_confirmation_cancel_and_save_use_isolated_data()
    {
        var (db,g,l)=await CreateAsync();var roots=new FirstRootApplication(new IsolatedFirstRootStore(db));var children=new ChildApplication(new IsolatedChildStore(db));
        var spouses=new SpouseApplication(new IsolatedSpouseStore(db));var profiles=new PersonProfileApplication(new IsolatedPersonProfileStore(db));var orders=new ChildOrderApplication(new IsolatedChildOrderStore(db));var succession=new SuccessionApplication(new IsolatedSuccessionStore(db));
        var father=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"冯生父",1));var child=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,father.PersonId,father.PlacementId,RootNameMode.Named,"冯嗣子",0,2,1));
        var target=Guid.NewGuid();var targetPlace=Guid.NewGuid();await using(var c=db.OpenContext()){var p=new Person(target,l,"冯嗣父",PersonSex.Male);p.SetGeneration(1);c.People.Add(p);c.Placements.Add(new Placement(targetPlace,l,target));await c.SaveChangesAsync();}
        await RunSta(async()=>
        {
            var w=new V1FirstRootWindow(roots,g,l,"冯",children,spouses,profiles,childOrders:orders,succession:succession,search:new SearchLocationApplication(new IsolatedSearchLocationStore(db)));w.Show();
            try
            {
                await w.ReadyForTest;
                async Task Attempt(bool accept)
                {
                    await w.SelectForTest(child.PersonId,child.PlacementId);
                    var card=w.CanvasForTest.Children.OfType<System.Windows.Controls.Border>().Single(x=>x.Tag is ChildNode n && n.PlacementId==child.PlacementId);
                    var menu=Assert.IsType<System.Windows.Controls.ContextMenu>(card.ContextMenu);var item=menu.Items.OfType<System.Windows.Controls.MenuItem>().Single(x=>Equals(x.Header,"挂接为嗣子"));
                    var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(30)};bool selected=false,answered=false;
                    timer.Tick+=(_,_)=>
                    {
                        var picker=w.OwnedWindows.OfType<Window>().FirstOrDefault(x=>x.Title=="选择嗣父");
                        if(!selected && picker is not null) selected=ChooseAttachPickerItem(picker,"冯嗣父", "冯生父");
                        var dialog=FindWindow(null,"确认承嗣影响");if(!answered && dialog!=IntPtr.Zero){GetWindowThreadProcessId(dialog,out var pid);if(pid==(uint)Environment.ProcessId){answered=true;PostMessage(dialog,0x0111,(IntPtr)(accept?6:7),IntPtr.Zero);}}
                    };
                    timer.Start();try{item.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));for(var i=0;i<1000 && !(answered && (accept?w.StatusForTest.Contains("已保存"):w.StatusForTest.Contains("已取消")));i++)await Task.Delay(10);Assert.True(selected);Assert.True(answered);Assert.Contains(accept?"已保存":"已取消",w.StatusForTest);}finally{timer.Stop();}
                }
                await Attempt(false);await using(var c=db.OpenContext())Assert.Empty(await c.Successions.ToListAsync());
                await Attempt(true);Assert.Equal(2,w.ChildCountForTest);Assert.Equal(child.PersonId,w.FocusForTest.Person);Assert.NotEqual(child.PlacementId,w.FocusForTest.Placement);
            }
            finally{w.Close();}
        });
    }
    [Fact, Trait("Category", "UI")]
    public async Task Succession_positions_share_person_and_display_reverse_generation_without_losing_focus()
    {
        var (db,g,l)=await CreateAsync(); var roots=new FirstRootApplication(new IsolatedFirstRootStore(db)); var children=new ChildApplication(new IsolatedChildStore(db));
        var spouses=new SpouseApplication(new IsolatedSpouseStore(db)); var profiles=new PersonProfileApplication(new IsolatedPersonProfileStore(db)); var orders=new ChildOrderApplication(new IsolatedChildOrderStore(db)); var succession=new SuccessionApplication(new IsolatedSuccessionStore(db));
        var birthFather=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"冯生父",1));
        var child=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,birthFather.PersonId,birthFather.PlacementId,RootNameMode.Named,"冯嗣子",0,2,1));
        await children.ExecuteAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,RootNameMode.Named,"冯后代",0,3,2));
        var target=Guid.NewGuid();var targetPlace=Guid.NewGuid();await using(var c=db.OpenContext()){var p=new Person(target,l,"冯嗣父",PersonSex.Male);p.SetGeneration(3);c.People.Add(p);c.Placements.Add(new Placement(targetPlace,l,target));await c.SaveChangesAsync();}
        var wife=await spouses.AddAsync(new(Guid.NewGuid(),g,l,target,targetPlace,RootNameMode.Named,"虚构嗣母"));
        var preview=await succession.PreviewAsync(g,l,child.PersonId,child.PlacementId,targetPlace);var adopted=await succession.CreateAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,targetPlace,preview.Evidence));
        for(var pass=0;pass<2;pass++) await RunSta(async()=>{var w=new V1FirstRootWindow(roots,g,l,"冯",children,spouses,profiles,childOrders:orders,succession:succession);w.Show();try{await w.ReadyForTest;Assert.Equal(3,w.ChildCountForTest);await w.SelectForTest(child.PersonId,child.PlacementId);Assert.Equal(child.PlacementId,w.FocusForTest.Placement);await w.SelectForTest(child.PersonId,adopted.HeirPlacementId);Assert.Equal(child.PersonId,w.FocusForTest.Person);Assert.Equal(adopted.HeirPlacementId,w.FocusForTest.Placement);Assert.Contains("生父：冯生父",w.FamilyTextForTest);Assert.Contains(wife.PersonId,w.MotherCandidateIdsForTest);}finally{w.Close();}});
        await RunSta(async () =>
        {
            var w = new V1FirstRootWindow(roots, g, l, "冯", children, spouses, profiles, childOrders: orders, succession: succession, expansion: new IsolatedExpansionStore(db)); w.Show();
            try
            {
                await w.ReadyForTest; await w.ToggleExpansionForTest(targetPlace);
                Assert.DoesNotContain(w.CanvasForTest.Children.OfType<System.Windows.Shapes.Polyline>(), x => Equals(x.Tag, adopted.HeirPlacementId));
                await w.ToggleExpansionForTest(targetPlace); await w.SelectForTest(child.PersonId, adopted.HeirPlacementId);
                Assert.Equal(System.Windows.Media.Brushes.DodgerBlue, w.CanvasForTest.Children.OfType<System.Windows.Shapes.Polyline>().Single(x => Equals(x.Tag, adopted.HeirPlacementId)).Stroke);
            }
            finally { w.Close(); }
        });
    }
    [Fact, Trait("Category", "UI")]
    public async Task Detached_child_remains_visible_with_parents_after_branch_deletion_and_reopen()
    {
        var (db, g, l) = await CreateAsync();
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db)); var children = new ChildApplication(new IsolatedChildStore(db));
        var spouses = new SpouseApplication(new IsolatedSpouseStore(db)); var profiles = new PersonProfileApplication(new IsolatedPersonProfileStore(db));
        var orders = new ChildOrderApplication(new IsolatedChildOrderStore(db)); var branches = new BranchApplication(new IsolatedBranchStore(db));
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "冯父", 1));
        await spouses.AddAsync(new(Guid.NewGuid(), g, l, root.PersonId, root.PlacementId, RootNameMode.Named, "虚构母"));
        var child = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, root.PersonId, root.PlacementId, RootNameMode.Named, "冯子", 1, 2, 1));
        await RunSta(async () =>
        {
            var w = new V1FirstRootWindow(roots, g, l, "冯", children, spouses, profiles, childOrders: orders, branches: branches); w.Show();
            try
            {
                await w.ReadyForTest; await w.DetachForTest(child.PersonId, child.PlacementId);
                Assert.Equal(2, w.NodeCountForTest); Assert.Contains("生父：冯父", w.FamilyTextForTest); Assert.Contains("生母：虚构母", w.FamilyTextForTest);
                await w.DeleteBranchForTest(root.PersonId, root.PlacementId); Assert.Equal(1, w.NodeCountForTest);
                await w.SelectForTest(child.PersonId, child.PlacementId); Assert.Contains("生父：冯父", w.FamilyTextForTest); Assert.Contains("生母：虚构母", w.FamilyTextForTest);
                w.BeginRootParentEditForTest(); var fatherInput = Assert.IsType<System.Windows.Controls.TextBox>(w.RootFatherInputForTest); fatherInput.Text = "虚构新父";
                var source = PresentationSource.FromVisual(fatherInput) ?? throw new InvalidOperationException("父母输入控件未显示。");
                fatherInput.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                for (var i = 0; i < 300 && !w.FamilyTextForTest.Contains("生父：虚构新父"); i++) await Task.Delay(10);
                Assert.Contains("生父：虚构新父", w.FamilyTextForTest); Assert.Contains("生母：虚构母", w.FamilyTextForTest);
            }
            finally { w.Close(); }
        });
        await RunSta(async () =>
        {
            var w = new V1FirstRootWindow(roots, g, l, "冯", children, spouses, profiles, childOrders: orders, branches: branches); w.Show();
            try { await w.ReadyForTest; Assert.Equal(1, w.NodeCountForTest); await w.SelectForTest(child.PersonId, child.PlacementId); Assert.Contains("生父：虚构新父", w.FamilyTextForTest); }
            finally { w.Close(); }
        });
    }
    [Fact, Trait("Category", "UI")]
    public async Task Child_order_updates_right_panel_and_focus_after_reopen()
    {
        var (db,g,l)=await CreateAsync(); var roots=new FirstRootApplication(new IsolatedFirstRootStore(db)); var children=new ChildApplication(new IsolatedChildStore(db)); var spouses=new SpouseApplication(new IsolatedSpouseStore(db)); var profiles=new PersonProfileApplication(new IsolatedPersonProfileStore(db)); var orders=new ChildOrderApplication(new IsolatedChildOrderStore(db));
        var root=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"冯父",1));
        var a=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,root.PersonId,root.PlacementId,RootNameMode.Named,"冯甲",0,2,1));
        var b=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,root.PersonId,root.PlacementId,RootNameMode.Named,"冯乙",0,2,1));
        await RunSta(async()=> { var w=new V1FirstRootWindow(roots,g,l,"冯",children,spouses,profiles,childOrders:orders); w.Show(); try { await w.ReadyForTest; await w.SelectForTest(b.PersonId,b.PlacementId); Assert.Contains("次子",w.FamilyTextForTest); await w.MoveChildOrderForTest(root.PlacementId,b.PlacementId,a.PlacementId); Assert.Contains("长子",w.FamilyTextForTest); Assert.Equal((b.PersonId,b.PlacementId),(w.FocusForTest.Person!.Value,w.FocusForTest.Placement!.Value)); } finally {w.Close();} });
        await RunSta(async()=> { var w=new V1FirstRootWindow(roots,g,l,"冯",children,spouses,profiles,childOrders:orders); w.Show(); try { await w.ReadyForTest; await w.SelectForTest(b.PersonId,b.PlacementId); Assert.Contains("长子",w.FamilyTextForTest); } finally {w.Close();} });
    }
    [Fact, Trait("Category", "UI")]
    public async Task Child_order_failure_keeps_intent_and_retry_saves()
    {
        var (db,g,l)=await CreateAsync(); var roots=new FirstRootApplication(new IsolatedFirstRootStore(db)); var children=new ChildApplication(new IsolatedChildStore(db)); var spouses=new SpouseApplication(new IsolatedSpouseStore(db)); var profiles=new PersonProfileApplication(new IsolatedPersonProfileStore(db)); var orders=new ChildOrderApplication(new IsolatedChildOrderStore(db));
        var root=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"冯父",1));
        var a=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,root.PersonId,root.PlacementId,RootNameMode.Named,"冯甲",0,2,1)); var b=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,root.PersonId,root.PlacementId,RootNameMode.Named,"冯乙",0,2,1));
        await using(var c=db.OpenContext()) await c.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailChildOrderUI BEFORE INSERT ON ChildOrderReceipts BEGIN SELECT RAISE(ABORT, 'injected'); END");
        await RunSta(async()=> { var w=new V1FirstRootWindow(roots,g,l,"冯",children,spouses,profiles,childOrders:orders); w.Show(); try { await w.ReadyForTest; await w.SelectForTest(b.PersonId,b.PlacementId); await w.MoveChildOrderForTest(root.PlacementId,b.PlacementId,a.PlacementId); Assert.True(w.ChildOrderPendingForTest); Assert.Contains("未保存",w.StatusForTest); Assert.False(w.CanCloseForOwner()); await using(var c=db.OpenContext()) await c.Database.ExecuteSqlRawAsync("DROP TRIGGER FailChildOrderUI"); await w.RetryChildOrderForTest(); Assert.False(w.ChildOrderPendingForTest); Assert.Contains("长子",w.FamilyTextForTest); } finally {w.Close();} });
    }
    [Fact, Trait("Category", "UI")]
    public async Task Sibling_draft_cancels_and_stale_mother_preserves_input()
    {
        var (db, g, l) = await CreateAsync();
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db)); var children = new ChildApplication(new IsolatedChildStore(db)); var spouses = new SpouseApplication(new IsolatedSpouseStore(db));
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "冯父", 1));
        var child = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, root.PersonId, root.PlacementId, RootNameMode.Named, "冯子", Generation: 2, ExpectedParentGeneration: 1));
        await using (var context = db.OpenContext()) { (await context.People.SingleAsync(x => x.Id == child.PersonId)).SetGeneration(6); await context.SaveChangesAsync(); }
        await RunSta(async () =>
        {
            var window = new V1FirstRootWindow(roots, g, l, "冯", children, spouses); window.Show();
            try
            {
                await window.ReadyForTest; await window.SelectForTest(child.PersonId, child.PlacementId);
                window.BeginSiblingForTest(); Assert.Null(window.GenerationInputForTest); window.SetInputForTest("取消"); window.CancelForTest(); Assert.Single(await children.ReadAsync(g, l));
                window.BeginSiblingForTest(); window.SetInputForTest("草稿");
                await spouses.SetMotherAsync(new(Guid.NewGuid(), g, l, root.PersonId, root.PlacementId, child.PersonId, null, null, false));
                await window.ConfirmForTest(); Assert.Equal("草稿", window.InputForTest); Assert.Contains("未保存", window.StatusForTest); Assert.Single(await children.ReadAsync(g, l));
                Assert.True(window.CanRebindChildForTest); await window.RebindChildForTest(); Assert.Equal("草稿", window.InputForTest);
                window.SetInputForTest("兄弟"); await window.ConfirmForTest();
                Assert.Null(window.InputForTest); Assert.Equal(2, window.ChildCountForTest); Assert.NotEqual(child.PersonId, window.FocusForTest.Person);
            }
            finally { if (window.InputForTest is not null) window.CancelForTest(); window.Close(); }
        });
    }
    [Fact, Trait("Category", "UI")]
    public async Task Explicit_cross_generation_facts_are_read_and_drawn_directly_after_reopen()
    {
        var (db, g, l) = await CreateAsync();
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db));
        var children = new ChildApplication(new IsolatedChildStore(db));
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "冯父", 8));
        var child = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, root.PersonId, root.PlacementId, RootNameMode.Named, "冯子", Generation: 9, ExpectedParentGeneration: 8));
        await using (var context = db.OpenContext())
        {
            var person = await context.People.SingleAsync(x => x.Id == child.PersonId);
            person.SetRootInformation(15, "", "");
            await context.SaveChangesAsync();
        }
        Assert.Equal(15, Assert.Single(await children.ReadAsync(g, l)).Generation);
        for (var i = 0; i < 2; i++) await RunSta(async () =>
        {
            var window = new V1FirstRootWindow(roots, g, l, "冯", children, new SpouseApplication(new IsolatedSpouseStore(db)));
            window.Show();
            try
            {
                await window.ReadyForTest; window.UpdateLayout();
                var cards = window.CanvasForTest.Children.OfType<System.Windows.Controls.Border>().ToArray();
                var father = Assert.Single(cards, x => x.Tag is RootNode);
                var son = Assert.Single(cards, x => x.Tag is ChildNode);
                var fatherX = System.Windows.Controls.Canvas.GetLeft(father);
                var sonX = System.Windows.Controls.Canvas.GetLeft(son);
                Assert.Equal(20, fatherX);
                Assert.True(sonX - fatherX > 700);
                var heading = Assert.Single(window.GenerationHeaderForTest.Children.OfType<System.Windows.Controls.TextBlock>(), x => x.Text == "第 8 世");
                Assert.Equal(20, System.Windows.Controls.Canvas.GetLeft(heading), 2);
                window.SetViewportForTest(1.5, 0);
                heading = Assert.Single(window.GenerationHeaderForTest.Children.OfType<System.Windows.Controls.TextBlock>(), x => x.Text == "第 8 世");
                Assert.Equal(30, System.Windows.Controls.Canvas.GetLeft(heading), 2);
                window.SetViewportForTest(1, 174);
                Assert.Contains(window.GenerationHeaderForTest.Children.OfType<System.Windows.Controls.TextBlock>(), x => x.Text == "第 9 世");
                var line = Assert.Single(window.CanvasForTest.Children.OfType<System.Windows.Shapes.Polyline>());
                Assert.Contains(line.Points, p => Math.Abs(p.X - sonX) < 0.1 && Math.Abs(p.Y - (System.Windows.Controls.Canvas.GetTop(son) + 17)) < 0.1);
            }
            finally { window.Close(); }
        });
        await using var verify = db.OpenContext();
        Assert.Equal(2, await verify.People.CountAsync()); Assert.Equal(2, await verify.Placements.CountAsync());
        Assert.Equal(1, await verify.BiologicalParents.CountAsync());
        Assert.Equal(15, (await verify.People.SingleAsync(x => x.Id == child.PersonId)).ExplicitGeneration);
    }
    [Fact, Trait("Category", "UI")]
    public async Task Identically_named_lineages_remain_distinct_when_selected_from_the_list()
    {
        var (db,g,l)=await CreateAsync();using var owned=db;
        var lines=new LineageApplication(new IsolatedLineageStore(db));var roots=new FirstRootApplication(new IsolatedFirstRootStore(db));
        var second=await lines.CreateAsync(new(Guid.NewGuid(),g,"虚构谱系","西房","虚构西村","主题","",""));
        var firstRoot=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"冯第一谱首",1));
        var secondRoot=await roots.ExecuteAsync(new(Guid.NewGuid(),g,second,RootNameMode.Named,"冯第二谱首",1));
        await RunSta(async()=>
        {
            var window=new V1FirstRootWindow(roots,g,l,"冯",new ChildApplication(new IsolatedChildStore(db)),lineages:lines);window.Show();
            try
            {
                await window.ReadyForTest;
                var list=window.LineageListForTest;
                var items=list.Items.OfType<LineageSummary>().ToArray();
                Assert.Equal(2,items.Length);Assert.All(items,x=>Assert.Equal("虚构谱系",x.Label));
                Assert.Equal(new[]{l,second}.Order(),items.Select(x=>x.Id).Order());
                list.SelectedItem=items.Single(x=>x.Id==second);
                for(var i=0;i<500 && (window.LineageForTest!=second || !window.HomeVisibleForTest || !list.IsEnabled);i++)await Task.Delay(10);
                Assert.Equal(second,window.LineageForTest);Assert.Contains("西房",window.HomeTextForTest);
                await window.EnterCanvasForTest(new(secondRoot.PersonId,secondRoot.PlacementId,"冯第二谱首"));
                Assert.Equal(secondRoot.PersonId,window.FocusForTest.Person);
                var secondHome=await lines.ReadHomeAsync(g,second);
                await lines.UpdateAsync(new(Guid.NewGuid(),g,second,"虚构谱系","西房","更新的虚构地区","主题","","",LineageApplication.Evidence(secondHome)));
                Assert.Equal("更新的虚构地区",(await lines.ReadHomeAsync(g,second)).Region);
                Assert.NotEqual("更新的虚构地区",(await lines.ReadHomeAsync(g,l)).Region);
                items=list.Items.OfType<LineageSummary>().ToArray();list.SelectedItem=items.Single(x=>x.Id==l);
                for(var i=0;i<500 && (window.LineageForTest!=l || !window.HomeVisibleForTest || !list.IsEnabled);i++)await Task.Delay(10);
                Assert.Equal(l,window.LineageForTest);await window.EnterCanvasForTest(new(firstRoot.PersonId,firstRoot.PlacementId,"冯第一谱首"));
                Assert.Equal(firstRoot.PersonId,window.FocusForTest.Person);
            }
            finally{window.Close();}
            var reopened=new V1FirstRootWindow(roots,g,l,"冯",new ChildApplication(new IsolatedChildStore(db)),lineages:lines);reopened.Show();
            try { await reopened.ReadyForTest;var items=reopened.LineageListForTest.Items.OfType<LineageSummary>().ToArray();Assert.Equal(2,items.Length);Assert.All(items,x=>Assert.Equal("虚构谱系",x.Label));Assert.Equal(new[]{l,second}.Order(),items.Select(x=>x.Id).Order()); }
            finally{reopened.Close();}
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Switching_lineages_shows_isolated_home_and_opens_root()
    {
        var (db,g,l)=await CreateAsync();var lines=new LineageApplication(new IsolatedLineageStore(db));var roots=new FirstRootApplication(new IsolatedFirstRootStore(db));
        var second=await lines.CreateAsync(new(Guid.NewGuid(),g,"另一谱","分类","地区","主题","",""));
        var root=await roots.ExecuteAsync(new(Guid.NewGuid(),g,second,RootNameMode.Named,"冯乙", 1));
        await RunSta(async()=>
        {
            var window=new V1FirstRootWindow(roots,g,l,"冯",new ChildApplication(new IsolatedChildStore(db)),new SpouseApplication(new IsolatedSpouseStore(db)),null,lines);window.Show();
            try {await window.ReadyForTest;await window.SwitchLineageForTest(second);Assert.Equal(second,window.LineageForTest);Assert.True(window.HomeVisibleForTest);Assert.Contains("人物总数：1",window.HomeTextForTest);Assert.Contains("创建首节点",window.HomeTextForTest);await window.EnterCanvasForTest(new(root.PersonId,root.PlacementId,"冯乙"));Assert.False(window.HomeVisibleForTest);Assert.Equal(root.PersonId,window.FocusForTest.Person);Assert.Equal(root.PlacementId,window.FocusForTest.Placement);await window.SwitchLineageForTest(l);Assert.Contains("人物总数：0",window.HomeTextForTest);Assert.Null(window.FocusForTest.Person);}
            finally {window.Close();}
        });
    }
    private sealed class FaultStore(IFirstRootStore inner) : IFirstRootStore
    {
        public bool FailBeforeSave, FailAfterSave, FailRead;
        public async Task<RootCreated> AddFirstAsync(AddFirstRoot command, CancellationToken cancellationToken)
        {
            if (FailBeforeSave) { FailBeforeSave = false; throw new InvalidOperationException("模拟写入失败"); }
            var result = await inner.AddFirstAsync(command, cancellationToken);
            if (FailAfterSave) { FailAfterSave = false; throw new InvalidOperationException("模拟提交结果丢失"); }
            return result;
        }
        public Task<RootProjection> ReadRootsAsync(Guid g, Guid l, CancellationToken cancellationToken)
        {
            if (FailRead) { FailRead = false; throw new InvalidOperationException("模拟读取失败"); }
            return inner.ReadRootsAsync(g, l, cancellationToken);
        }
    }
    private static async Task<(IsolatedTestDatabase Db, Guid Genealogy, Guid Lineage)> CreateAsync()
    {
        var db = IsolatedTestDatabase.CreateNew(); var g = Guid.NewGuid(); var l = Guid.NewGuid();
        await using var context = db.OpenContext(); await context.Database.EnsureCreatedAsync();
        context.Genealogies.Add(new Genealogy(g, "虚构项目", "冯")); context.Lineages.Add(new Lineage(l, g, "虚构谱系")); await context.SaveChangesAsync();
        return (db, g, l);
    }
    [Fact, Trait("Category", "UI")]
    public async Task Named_root_replays_uncertain_commit_preserves_focus_and_reloads()
    {
        var (db, g, l) = await CreateAsync(); var store = new FaultStore(new IsolatedFirstRootStore(db));
        await RunSta(async () =>
        {
            var window = new V1FirstRootWindow(new FirstRootApplication(store), g, l, "冯"); window.Show();
            try
            {
                await window.ReadyForTest; window.BeginForTest(); window.SetGenerationForTest("1"); window.SetInputForTest("初稿"); store.FailBeforeSave = true;
                await window.ConfirmForTest(); Assert.Equal("初稿", window.InputForTest); Assert.False(window.InputReadOnlyForTest); Assert.Contains("未保存", window.StatusForTest);
                window.SetInputForTest("朝阳"); store.FailAfterSave = true;
                await window.ConfirmForTest(); Assert.Equal("朝阳", window.InputForTest); Assert.Contains("未确认", window.StatusForTest); Assert.False(window.CanCloseForOwner());
                await window.RetryForTest(); Assert.Null(window.InputForTest); Assert.Equal(1, window.NodeCountForTest);
                var focus = window.FocusForTest; Assert.NotNull(focus.Person); Assert.NotNull(focus.Placement); Assert.NotEqual(focus.Person, focus.Placement);
                await window.ReloadForTest(); Assert.Equal(focus, window.FocusForTest); Assert.Equal(1, window.NodeCountForTest);
            }
            finally { window.Close(); }
        });
        await using var verify = db.OpenContext(); Assert.Equal("冯朝阳", (await verify.People.SingleAsync()).Name); Assert.Equal(1, await verify.Placements.CountAsync());
        await RunSta(async () => { var window = new V1FirstRootWindow(new FirstRootApplication(new IsolatedFirstRootStore(db)), g, l, "冯"); window.Show(); try { await window.ReadyForTest; Assert.Equal(1, window.NodeCountForTest); } finally { window.Close(); } });
    }
    [Fact, Trait("Category", "UI")]
    public async Task Blank_and_cancel_do_not_create_person_and_refresh_failure_reports_saved()
    {
        var (db, g, l) = await CreateAsync(); var store = new FaultStore(new IsolatedFirstRootStore(db));
        await RunSta(async () =>
        {
            var window = new V1FirstRootWindow(new FirstRootApplication(store), g, l, "冯"); window.Show();
            try
            {
                await window.ReadyForTest; window.BeginForTest(); window.SetGenerationForTest("1"); window.SetInputForTest("暂不提交"); window.CancelForTest();
                Assert.Empty((await new FirstRootApplication(store).ReadAsync(g,l)).Nodes);
                window.BeginForTest(); window.SetGenerationForTest("1"); window.SetInputForTest("  "); await window.ConfirmForTest();
                Assert.Empty((await new FirstRootApplication(store).ReadAsync(g,l)).Nodes);
                window.SetInputForTest("甲"); store.FailRead = true; await window.ConfirmForTest();
                Assert.Contains("已保存，但画布读取失败", window.StatusForTest); var focus = window.FocusForTest;
                Assert.NotNull(focus.Person); Assert.NotNull(focus.Placement);
                await window.ReloadForTest(); Assert.Equal(focus, window.FocusForTest); Assert.Equal(1, window.NodeCountForTest);
            }
            finally { window.Close(); }
        });
        await using var verify = db.OpenContext(); Assert.Equal("冯甲", (await verify.People.SingleAsync()).Name);
    }
    [Fact, Trait("Category", "UI")]
    public async Task Routed_enter_commits_and_escape_cancels_input()
    {
        var (db, g, l) = await CreateAsync();
        await RunSta(async () =>
        {
            var window = new V1FirstRootWindow(new FirstRootApplication(new IsolatedFirstRootStore(db)), g, l, "冯"); window.Show();
            try
            {
                await window.ReadyForTest; window.BeginForTest(); window.SetGenerationForTest("1");
                var host = Assert.IsType<System.Windows.Controls.StackPanel>(window.InputHostForTest);
                Assert.Equal("冯", Assert.IsType<System.Windows.Controls.TextBlock>(host.Children[0]).Text);
                Assert.Same(window.InputControlForTest, host.Children[1]);
                window.SetInputForTest("取消");
                SendKey(window, Key.Escape); Assert.Null(window.InputForTest); Assert.Null(window.InputHostForTest);
                window.BeginForTest(); window.SetGenerationForTest("1"); window.SetInputForTest("朝阳"); SendKey(window, Key.Enter);
                for (var i = 0; i < 200 && window.NodeCountForTest == 0; i++) await Task.Delay(10);
                Assert.Equal(1, window.NodeCountForTest); Assert.NotNull(window.FocusForTest.Placement); Assert.Null(window.InputHostForTest);
            }
            finally { if (window.InputForTest is not null && !window.InputReadOnlyForTest) window.CancelForTest(); window.Close(); }
        });
        await using var context = db.OpenContext(); Assert.Equal("冯朝阳", (await context.People.SingleAsync()).Name);
    }
    private sealed class FaultChildStore(IChildStore inner) : IChildStore
    {
        public bool FailBefore, FailAfter;
        public async Task<ChildCreated> AddAsync(AddChild command, CancellationToken cancellationToken)
        {
            if (FailBefore) { FailBefore = false; throw new InvalidOperationException("模拟提交前失败"); }
            var result = await inner.AddAsync(command, cancellationToken);
            if (FailAfter) { FailAfter = false; throw new InvalidOperationException("模拟提交结果丢失"); }
            return result;
        }
        public Task<IReadOnlyList<ChildNode>> ReadAsync(Guid g, Guid l, CancellationToken cancellationToken) => inner.ReadAsync(g, l, cancellationToken);
        public Task<bool> HasReceiptAsync(Guid id, CancellationToken cancellationToken) => inner.HasReceiptAsync(id, cancellationToken);
    }
    [Fact, Trait("Category", "UI")]
    public async Task Workbench_offers_explicit_repair_of_damaged_order()
    {
        var (db, g, l) = await CreateAsync(); var roots = new FirstRootApplication(new IsolatedFirstRootStore(db));
        var spouses = new SpouseApplication(new IsolatedSpouseStore(db));
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "冯父", 1));
        var a = await spouses.AddAsync(new(Guid.NewGuid(), g, l, root.PersonId, root.PlacementId, RootNameMode.Named, "李氏"));
        var b = await spouses.AddAsync(new(Guid.NewGuid(), g, l, root.PersonId, root.PlacementId, RootNameMode.Named, "王氏"));
        await using (var c = db.OpenContext()) { var row = await c.SpouseOrderEntries.SingleAsync(x => x.UnionId == b.UnionId); row.Position = 3; await c.SaveChangesAsync(); }
        await RunSta(async () =>
        {
            var window = new V1FirstRootWindow(roots, g, l, "冯", new ChildApplication(new IsolatedChildStore(db)), spouses); window.Show();
            try
            {
                await window.ReadyForTest; await window.SelectForTest(root.PersonId, root.PlacementId);
                Assert.NotNull(window.RepairButtonForTest);
                var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _ = Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
                {
                    try
                    {
                        V1SpouseOrderRepairWindow? dialog = null;
                        for (var i = 0; i < 300 && dialog is null; i++) { await Task.Delay(10); dialog = window.OwnedWindows.OfType<V1SpouseOrderRepairWindow>().SingleOrDefault(); }
                        Assert.NotNull(dialog); Assert.False(dialog!.SaveButtonForTest.IsEnabled);
                        dialog.CandidateButtonsForTest.Single(x => x.Content.ToString()!.Contains("王氏")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                        Assert.False(dialog.SaveButtonForTest.IsEnabled);
                        dialog.CandidateButtonsForTest.Single(x => x.Content.ToString()!.Contains("李氏")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                        Assert.True(dialog.SaveButtonForTest.IsEnabled); dialog.SaveButtonForTest.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                        for (var i = 0; i < 300 && dialog.IsVisible; i++) await Task.Delay(10);
                        Assert.False(dialog.IsVisible); finished.SetResult();
                    }
                    catch (Exception error) { finished.SetException(error); foreach (var d in window.OwnedWindows.OfType<V1SpouseOrderRepairWindow>().ToArray()) d.Close(); }
                });
                window.RepairButtonForTest!.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                await finished.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var read = await spouses.ReadSnapshotAsync(g, l, root.PersonId, root.PlacementId); Assert.Equal(new[] { b.UnionId, a.UnionId }, read.Nodes.Select(x => x.UnionId));
            }
            finally { window.Close(); }
        });
    }
    [Fact, Trait("Category", "UI")]
    public async Task Stale_child_draft_is_preserved_and_can_be_explicitly_rebound()
    {
        var (db, g, l) = await CreateAsync();
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db));
        var children = new ChildApplication(new IsolatedChildStore(db));
        var spouses = new SpouseApplication(new IsolatedSpouseStore(db));
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "冯父", 1));
        var first = await spouses.AddAsync(new(Guid.NewGuid(), g, l, root.PersonId, root.PlacementId, RootNameMode.Named, "李氏"));
        var second = await spouses.AddAsync(new(Guid.NewGuid(), g, l, root.PersonId, root.PlacementId, RootNameMode.Named, "王氏"));
        await RunSta(async () =>
        {
            var window = new V1FirstRootWindow(roots, g, l, "冯", children, spouses); window.Show();
            try
            {
                await window.ReadyForTest; await window.SelectForTest(root.PersonId, root.PlacementId);
                window.BeginChildForTest(); window.SetInputForTest("保留");
                await spouses.MoveAsync(new(Guid.NewGuid(), g, l, root.PersonId, root.PlacementId, second.UnionId, first.UnionId, 2));
                await window.ConfirmForTest(); Assert.Equal("保留", window.InputForTest); Assert.True(window.CanRebindChildForTest);
                Assert.Empty(await children.ReadAsync(g, l)); Assert.False(window.CanCloseForOwner());
                await window.RebindChildForTest(); Assert.Equal("保留", window.InputForTest); Assert.False(window.CanRebindChildForTest);
                await window.ConfirmForTest(); Assert.Null(window.InputForTest);
                Assert.Equal(second.PersonId, Assert.Single(await children.ReadAsync(g, l)).MotherId);
            }
            finally { window.Close(); }
        });
    }
    [Fact, Trait("Category", "UI")]
    public async Task Child_and_spouse_flow_preserves_focus_and_clear_across_reopen()
    {
        var (db, g, l) = await CreateAsync();
        var rootApp = new FirstRootApplication(new IsolatedFirstRootStore(db));
        var childApp = new ChildApplication(new IsolatedChildStore(db));
        var spouseApp = new SpouseApplication(new IsolatedSpouseStore(db));
        var root = await rootApp.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "冯父", 1));
        (Guid? Person, Guid? Placement) focus = default;
        await RunSta(async () =>
        {
            var window = new V1FirstRootWindow(rootApp, g, l, "冯", childApp, spouseApp); window.Show();
            try
            {
                await window.ReadyForTest; await window.SelectForTest(root.PersonId, root.PlacementId);
                window.BeginChildForTest(); window.SetInputForTest("取消"); window.CancelForTest();
                Assert.Empty(await childApp.ReadAsync(g, l));
                window.BeginChildForTest(); Assert.Null(window.GenerationInputForTest); window.SetInputForTest("子"); await window.ConfirmForTest(); focus = window.FocusForTest;
                Assert.NotNull(focus.Person); Assert.NotEqual(root.PersonId, focus.Person); Assert.NotNull(focus.Placement); Assert.Equal(1, window.ChildCountForTest);
                await window.ChooseMotherForTest(null);
                await window.SelectForTest(root.PersonId, root.PlacementId);
                window.BeginSpouseForTest(); Assert.Single(Assert.IsType<System.Windows.Controls.StackPanel>(window.InputHostForTest).Children);
                window.SetInputForTest("李氏"); await window.ConfirmForTest();
                await window.SelectForTest(focus.Person!.Value, focus.Placement!.Value);
                var savedChild = Assert.Single(await childApp.ReadAsync(g, l)); Assert.True(savedChild.MotherExplicitlyCleared); Assert.Equal(2, savedChild.Generation);
                await window.ReloadForTest(); Assert.Equal(focus, window.FocusForTest);
            }
            finally { window.Close(); }
        });
        await RunSta(async () =>
        {
            var window = new V1FirstRootWindow(rootApp, g, l, "冯", childApp, spouseApp); window.Show();
            try { await window.ReadyForTest; Assert.Equal(1, window.ChildCountForTest); }
            finally { window.Close(); }
        });
        await using var context = db.OpenContext();
        Assert.Equal("冯子", (await context.People.SingleAsync(x => x.Id == focus.Person)).Name);
        Assert.Empty(await context.BiologicalParents.Where(x => x.ChildId == focus.Person && x.Role == ParentRole.Mother).ToListAsync());
    }
    [Fact, Trait("Category", "UI")]
    public async Task Child_failure_preserves_editable_draft_and_uncertain_commit_replays()
    {
        var (db, g, l) = await CreateAsync();
        var rootApp = new FirstRootApplication(new IsolatedFirstRootStore(db));
        var root = await rootApp.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "冯父", 1));
        var store = new FaultChildStore(new IsolatedChildStore(db));
        await RunSta(async () =>
        {
            var window = new V1FirstRootWindow(rootApp, g, l, "冯", new ChildApplication(store), new SpouseApplication(new IsolatedSpouseStore(db))); window.Show();
            try
            {
                await window.ReadyForTest; await window.SelectForTest(root.PersonId, root.PlacementId);
                window.BeginChildForTest(); window.SetInputForTest("初稿"); store.FailBefore = true; await window.ConfirmForTest();
                Assert.Equal("初稿", window.InputForTest); Assert.False(window.InputReadOnlyForTest); Assert.Contains("未保存", window.StatusForTest);
                window.SetInputForTest("新名"); store.FailAfter = true; await window.ConfirmForTest();
                Assert.Contains("未确认", window.StatusForTest); Assert.False(window.CanCloseForOwner());
                await window.RetryFamilyForTest(); Assert.Null(window.InputForTest); Assert.Equal(1, window.ChildCountForTest);
                Assert.NotEqual(root.PersonId, window.FocusForTest.Person);
            }
            finally { window.Close(); }
        });
        await using var context = db.OpenContext(); Assert.Single(await context.People.Where(x => x.Name == "冯新名").ToListAsync());
    }
    [Fact, Trait("Category", "UI")]
    public async Task Empty_child_profile_can_be_named_and_sex_changed_without_replacing_identity()
    {
        var (db, g, l) = await CreateAsync();
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db));
        var children = new ChildApplication(new IsolatedChildStore(db));
        var spouses = new SpouseApplication(new IsolatedSpouseStore(db));
        var profiles = new PersonProfileApplication(new IsolatedPersonProfileStore(db));
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "冯父", 1));
        var child = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, root.PersonId, root.PlacementId, RootNameMode.Named, "冯子", Generation: 2, ExpectedParentGeneration: 1));
        await RunSta(async () =>
        {
            var window = new V1FirstRootWindow(roots, g, l, "冯", children, spouses, profiles); window.Show();
            try
            {
                await window.ReadyForTest; await window.SelectForTest(child.PersonId, child.PlacementId);
                await window.EditProfileForTest("冯女", PersonSex.Female);
                Assert.Equal((child.PersonId, child.PlacementId), window.FocusForTest);
                await window.ReloadForTest();
                Assert.Equal((child.PersonId, child.PlacementId), window.FocusForTest);
            }
            finally { window.Close(); }
        });
        var profile = await profiles.ReadAsync(g, l, child.PersonId, child.PlacementId);
        Assert.Equal("冯女", profile.Name); Assert.Equal(PersonSex.Female, profile.Sex);
    }
    [Fact, Trait("Category", "UI")]
    public async Task Child_descendants_remain_within_scrollable_canvas_after_viewport_change()
    {
        var (db, g, l) = await CreateAsync(); var roots = new FirstRootApplication(new IsolatedFirstRootStore(db));
        var children = new ChildApplication(new IsolatedChildStore(db)); var spouses = new SpouseApplication(new IsolatedSpouseStore(db));
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "冯父", 1));
        var person = root.PersonId; var placement = root.PlacementId;
        for (var i = 0; i < 5; i++)
        {
            var child = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, person, placement, RootNameMode.Named, "冯子" + i, Generation: i + 2, ExpectedParentGeneration: i + 1));
            person = child.PersonId; placement = child.PlacementId;
        }
        await RunSta(async () =>
        {
            var window = new V1FirstRootWindow(roots, g, l, "冯", children, spouses); window.Show();
            try
            {
                await window.ReadyForTest; window.Width = 850; window.UpdateLayout();
                window.ScrollForTest.ScrollToHorizontalOffset(500); window.UpdateLayout();
                var last = window.CanvasForTest.Children.OfType<System.Windows.Controls.Border>().Single(x => x.Tag is ChildNode n && n.PersonId == person);
                Assert.True(window.CanvasForTest.MinWidth >= System.Windows.Controls.Canvas.GetLeft(last) + last.ActualWidth);
                Assert.True(window.ScrollForTest.ExtentWidth > window.ScrollForTest.ViewportWidth);
            }
            finally { window.Close(); }
        });
    }
    [Fact, Trait("Category", "UI")]
    public async Task Focused_spouse_fixed_cards_empty_node_and_child_preview_follow_layout()
    {
        var (db, g, l) = await CreateAsync();
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db));
        var children = new ChildApplication(new IsolatedChildStore(db));
        var spouses = new SpouseApplication(new IsolatedSpouseStore(db));
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "冯父", 1));
        var child = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, root.PersonId, root.PlacementId, RootNameMode.Named, "冯子", Generation: 2, ExpectedParentGeneration: 1));
        await spouses.AddAsync(new(Guid.NewGuid(), g, l, root.PersonId, root.PlacementId, RootNameMode.Named, "李氏"));
        await RunSta(async () =>
        {
            var window = new V1FirstRootWindow(roots, g, l, "冯", children, spouses); window.Show();
            try
            {
                await window.ReadyForTest; await window.SelectForTest(root.PersonId, root.PlacementId); window.UpdateLayout();
                var canvas = window.CanvasForTest;
                Assert.Single(canvas.Children.OfType<System.Windows.Controls.Border>(), x => x.Tag is SpouseNode);
                var blank = Assert.Single(canvas.Children.OfType<System.Windows.Controls.Border>(), x => x.Tag is ChildNode);
                Assert.Equal("子", Assert.IsType<System.Windows.Controls.TextBlock>(blank.Child).Text);
                Assert.Equal(110, blank.ActualWidth); Assert.Equal(34, blank.ActualHeight);
                var edge = Assert.Single(canvas.Children.OfType<System.Windows.Shapes.Polyline>());
                Assert.Contains(edge.Points, p => Math.Abs(p.X - System.Windows.Controls.Canvas.GetLeft(blank)) < 0.1 &&
                    Math.Abs(p.Y - (System.Windows.Controls.Canvas.GetTop(blank) + blank.ActualHeight / 2)) < 0.1);
                var oldTop = System.Windows.Controls.Canvas.GetTop(blank);
                window.BeginChildForTest(); window.UpdateLayout();
                Assert.Equal(2, canvas.Children.OfType<System.Windows.Shapes.Polyline>().Count());
                Assert.True(System.Windows.Controls.Canvas.GetTop(window.InputHostForTest!) > oldTop);
                Assert.Single(await children.ReadAsync(g, l));
                window.CancelForTest();
                Assert.Single(canvas.Children.OfType<System.Windows.Shapes.Polyline>());
                window.ClearFocusForTest();
                Assert.DoesNotContain(canvas.Children.OfType<System.Windows.Controls.Border>(), x => x.Tag is SpouseNode);
                await window.SelectForTest(child.PersonId, child.PlacementId);
                Assert.DoesNotContain(canvas.Children.OfType<System.Windows.Controls.Border>(), x => x.Tag is SpouseNode);
            }
            finally { window.Close(); }
        });
    }
    [Fact, Trait("Category", "UI")]
    public async Task Same_named_birth_and_heir_mothers_keep_distinct_identity_and_clear_state()
    {
        var (db,g,l)=await CreateAsync();using var owned=db;
        var roots=new FirstRootApplication(new IsolatedFirstRootStore(db));var children=new ChildApplication(new IsolatedChildStore(db));
        var spouses=new SpouseApplication(new IsolatedSpouseStore(db));var succession=new SuccessionApplication(new IsolatedSuccessionStore(db));
        var father=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"冯生父",1));
        var child=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,father.PersonId,father.PlacementId,RootNameMode.Named,"冯子",0,2,1));
        var first=await spouses.AddAsync(new(Guid.NewGuid(),g,l,father.PersonId,father.PlacementId,RootNameMode.Named,"虚构同名生母"));
        var second=await spouses.AddAsync(new(Guid.NewGuid(),g,l,father.PersonId,father.PlacementId,RootNameMode.Named,"虚构同名生母"));
        var heirFather=Guid.NewGuid();var heirPlace=Guid.NewGuid();
        await using(var c=db.OpenContext()){var p=new Person(heirFather,l,"冯嗣父",PersonSex.Male);p.SetGeneration(1);c.People.Add(p);c.Placements.Add(new Placement(heirPlace,l,heirFather));await c.SaveChangesAsync();}
        var h1=await spouses.AddAsync(new(Guid.NewGuid(),g,l,heirFather,heirPlace,RootNameMode.Named,"虚构同名嗣母"));
        var h2=await spouses.AddAsync(new(Guid.NewGuid(),g,l,heirFather,heirPlace,RootNameMode.Named,"虚构同名嗣母"));
        var preview=await succession.PreviewAsync(g,l,child.PersonId,child.PlacementId,heirPlace);
        var heir=await succession.CreateAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,heirPlace,preview.Evidence));
        await RunSta(async()=>
        {
            V1FirstRootWindow Create()=>new(roots,g,l,"冯",children,spouses,succession:succession);
            var w=Create();w.Show();
            try
            {
                await w.ReadyForTest;await w.SelectForTest(child.PersonId,child.PlacementId);
                Assert.Equal(new[]{first.PersonId,second.PersonId},w.MotherCandidateIdsForTest);
                Assert.Contains("生母",w.FamilyTextForTest.Split('\n'));
                Assert.Equal(2,w.MotherChoiceLabelsForTest.Count(x=>x=="虚构同名生母"));
                Assert.Contains("生母：主动清空",w.MotherChoiceLabelsForTest);
                await w.ChooseMotherForTest(second.PersonId);Assert.Equal(second.PersonId,Assert.Single(await children.ReadAsync(g,l),x=>x.PlacementId==child.PlacementId).MotherId);
                await w.ChooseMotherForTest(null);Assert.True(Assert.Single(await children.ReadAsync(g,l),x=>x.PlacementId==child.PlacementId).MotherExplicitlyCleared);
                await w.ChooseMotherForTest(second.PersonId);Assert.Equal(second.PersonId,Assert.Single(await children.ReadAsync(g,l),x=>x.PlacementId==child.PlacementId).MotherId);
                await w.SelectForTest(child.PersonId,heir.HeirPlacementId);
                Assert.Equal(new[]{h1.PersonId,h2.PersonId},w.MotherCandidateIdsForTest);
                Assert.Contains("嗣母",w.FamilyTextForTest.Split('\n'));
                Assert.Equal(2,w.MotherChoiceLabelsForTest.Count(x=>x=="虚构同名嗣母"));
                Assert.Contains("嗣母：主动清空",w.MotherChoiceLabelsForTest);
                await w.ChooseMotherForTest(h2.PersonId);Assert.Equal(h2.PersonId,(await succession.ReadAsync(g,l,heir.HeirPlacementId))!.MotherId);
                await w.ChooseMotherForTest(null);Assert.True((await succession.ReadAsync(g,l,heir.HeirPlacementId))!.MotherCleared);
                await w.ChooseMotherForTest(h2.PersonId);Assert.Equal(second.PersonId,Assert.Single(await children.ReadAsync(g,l),x=>x.PlacementId==child.PlacementId).MotherId);
            }
            finally{w.Close();}
            w=Create();w.Show();try{await w.ReadyForTest;await w.SelectForTest(child.PersonId,child.PlacementId);Assert.Equal(second.PersonId,Assert.Single(await children.ReadAsync(g,l),x=>x.PlacementId==child.PlacementId).MotherId);await w.SelectForTest(child.PersonId,heir.HeirPlacementId);Assert.Equal(h2.PersonId,(await succession.ReadAsync(g,l,heir.HeirPlacementId))!.MotherId);Assert.Equal(2,w.MotherChoiceLabelsForTest.Count(x=>x=="虚构同名嗣母"));}finally{w.Close();}
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Child_mother_selector_only_offers_current_fathers_spouses()
    {
        var (db, g, l) = await CreateAsync();
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db));
        var children = new ChildApplication(new IsolatedChildStore(db));
        var spouses = new SpouseApplication(new IsolatedSpouseStore(db));
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "冯父", 1));
        var child = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, root.PersonId, root.PlacementId, RootNameMode.Named, "冯子", Generation: 2, ExpectedParentGeneration: 1));
        var first = await spouses.AddAsync(new(Guid.NewGuid(), g, l, root.PersonId, root.PlacementId, RootNameMode.Named, "李氏"));
        var second = await spouses.AddAsync(new(Guid.NewGuid(), g, l, root.PersonId, root.PlacementId, RootNameMode.Named, "王氏"));
        var outsider = Guid.NewGuid();
        await using (var context = db.OpenContext()) { context.People.Add(new Person(outsider, l, "其他女性", PersonSex.Female)); await context.SaveChangesAsync(); }
        await RunSta(async () =>
        {
            var window = new V1FirstRootWindow(roots, g, l, "冯", children, spouses); window.Show();
            try
            {
                await window.ReadyForTest; await window.SelectForTest(child.PersonId, child.PlacementId);
                Assert.Equal(new[] { first.PersonId, second.PersonId }, window.MotherCandidateIdsForTest);
                await window.ChooseMotherForTest(second.PersonId);
                Assert.Equal(second.PersonId, Assert.Single(await children.ReadAsync(g, l)).MotherId);
                await window.ChooseMotherForTest(null);
                Assert.True(Assert.Single(await children.ReadAsync(g, l)).MotherExplicitlyCleared);
            }
            finally { window.Close(); }
        });
    }
    private static void SendKey(V1FirstRootWindow window, Key key)
    {
        var input = Assert.IsType<System.Windows.Controls.TextBox>(window.InputControlForTest);
        var source = PresentationSource.FromVisual(input) ?? throw new InvalidOperationException("输入控件未显示。");
        input.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
    }
    [Fact, Trait("Category", "UI")]
    public async Task Canvas_fills_viewport_and_blank_click_commits()
    {
        var (db, g, l) = await CreateAsync();
        await RunSta(async () =>
        {
            var window = new V1FirstRootWindow(new FirstRootApplication(new IsolatedFirstRootStore(db)), g, l, "冯"); window.Show();
            try
            {
                await window.ReadyForTest; window.Width = 1500; window.Height = 900; window.UpdateLayout();
                Assert.True(window.CanvasForTest.ActualWidth >= window.ScrollForTest.ViewportWidth - 2);
                Assert.True(window.CanvasForTest.ActualHeight >= window.ScrollForTest.ViewportHeight - 2);
                window.BeginForTest(); window.SetGenerationForTest("1"); window.SetInputForTest("朝阳");
                var canvas = window.CanvasForTest;
                canvas.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
                canvas.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
                for (var i = 0; i < 200 && window.NodeCountForTest == 0; i++) await Task.Delay(10);
                Assert.Equal(1, window.NodeCountForTest);
            }
            finally { if (window.InputForTest is not null && !window.InputReadOnlyForTest) window.CancelForTest(); window.Close(); }
        });
    }
    [Fact, Trait("Category", "UI")]
    public async Task Existing_workbench_opens_isolated_sample_and_refuses_exit_with_pending_input()
    {
        await using var legacyDb = new TestDatabase(); await legacyDb.MigrateAsync();
        var options = new DbContextOptionsBuilder<ZupuDbContext>().UseSqlite($"Data Source={legacyDb.DatabasePath};Pooling=False").Options;
        await RunSta(async () =>
        {
            Task<IsolatedSample>? sample = null;
            Task<IsolatedSample> Sample() => sample ??= IsolatedSample.CreateAsync();
            var window = new WorkbenchProfileWindow(new TargetContextCoordinator(options)) { IsolatedSampleProvider = Sample }; window.Show();
            try
            {
                await window.InitializeForTest(); await window.OpenV1SampleForTest();
                var isolated = Assert.Single(window.OwnedWindows.OfType<V1FirstRootWindow>()); await isolated.ReadyForTest;
                isolated.BeginForTest(); isolated.SetInputForTest("草稿");
                Assert.False(await window.PrepareForOwnerExitAsync());
                isolated.CancelForTest(); isolated.BeginForTest(); isolated.SetGenerationForTest("1"); isolated.SetInputForTest("甲"); await isolated.ConfirmForTest(); var focus = isolated.FocusForTest;
                isolated.Close(); await window.OpenV1SampleForTest();
                var reopened = Assert.Single(window.OwnedWindows.OfType<V1FirstRootWindow>()); await reopened.ReadyForTest;
                Assert.Equal(1, reopened.NodeCountForTest); Assert.NotNull(focus.Placement); reopened.Close();
            }
            finally { if (await window.PrepareForOwnerExitAsync()) window.Close(); }
            var next = new WorkbenchProfileWindow(new TargetContextCoordinator(options)) { IsolatedSampleProvider = Sample }; next.Show();
            try
            {
                await next.InitializeForTest(); await next.OpenV1SampleForTest();
                var reopened = Assert.Single(next.OwnedWindows.OfType<V1FirstRootWindow>()); await reopened.ReadyForTest;
                Assert.Equal(1, reopened.NodeCountForTest); reopened.Close();
            }
            finally { if (await next.PrepareForOwnerExitAsync()) next.Close(); }
        });
        await using var legacy = legacyDb.CreateContext(); Assert.Empty(await legacy.People.ToListAsync());
    }
    [Fact, Trait("Category", "UI")]
    public async Task Selected_position_highlights_only_its_ancestor_edges()
    {
        var (db, genealogy, lineage) = await CreateAsync(); using var owned = db;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db));
        var children = new ChildApplication(new IsolatedChildStore(db));
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), genealogy, lineage, RootNameMode.Named, "冯虚构根", 1));
        var first = await children.ExecuteAsync(new(Guid.NewGuid(), genealogy, lineage, root.PersonId, root.PlacementId, RootNameMode.Named, "冯虚构甲", 0, 2, 1));
        var second = await children.ExecuteAsync(new(Guid.NewGuid(), genealogy, lineage, root.PersonId, root.PlacementId, RootNameMode.Named, "冯虚构乙", 0, 2, 1));
        await RunSta(async () =>
        {
            var window = new V1FirstRootWindow(roots, genealogy, lineage, "冯", children); window.Show();
            try
            {
                await window.ReadyForTest;
                await window.SelectForTest(first.PersonId, first.PlacementId);
                var lines = window.CanvasForTest.Children.OfType<System.Windows.Shapes.Polyline>().ToArray();
                Assert.Equal(System.Windows.Media.Brushes.DodgerBlue, lines.Single(x => Equals(x.Tag, first.PlacementId)).Stroke);
                Assert.Equal(System.Windows.Media.Brushes.Gray, lines.Single(x => Equals(x.Tag, second.PlacementId)).Stroke);
                await window.SelectForTest(root.PersonId, root.PlacementId);
                Assert.All(window.CanvasForTest.Children.OfType<System.Windows.Shapes.Polyline>(), x => Assert.Equal(System.Windows.Media.Brushes.Gray, x.Stroke));
            }
            finally { window.Close(); }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Canvas_redraw_preserves_child_draft_and_focus()
    {
        var (db, genealogy, lineage) = await CreateAsync(); using var owned = db;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db));
        var children = new ChildApplication(new IsolatedChildStore(db));
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), genealogy, lineage, RootNameMode.Named, "冯虚构父", 1));
        await RunSta(async () =>
        {
            var window = new V1FirstRootWindow(roots, genealogy, lineage, "冯", children); window.Show();
            try
            {
                await window.ReadyForTest;
                await window.SelectForTest(root.PersonId, root.PlacementId);
                window.BeginChildForTest(); window.SetInputForTest("未完成");
                Assert.True(window.DraftAttachedForTest);
                Assert.True(window.DraftFocusedForTest);
                window.RedrawForTest();
                Assert.Equal("未完成", window.InputForTest);
                Assert.True(window.DraftAttachedForTest);
                Assert.True(window.DraftFocusedForTest);
                window.CancelForTest();
            }
            finally { window.Close(); }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Existing_unmarked_lineage_keeps_its_previous_open_state()
    {
        var (db, g, l) = await CreateAsync(); using var owned = db;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db)); var children = new ChildApplication(new IsolatedChildStore(db));
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"冯旧根",1));
        var child = await children.ExecuteAsync(new(Guid.NewGuid(),g,l,root.PersonId,root.PlacementId,RootNameMode.Named,"冯旧子",0,2,1));
        await children.ExecuteAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,RootNameMode.Named,"冯旧孙",0,3,2));
        await RunSta(async () =>
        {
            var w = new V1FirstRootWindow(roots,g,l,"冯",children,expansion:new IsolatedExpansionStore(db)); w.Show();
            try { await w.ReadyForTest; Assert.Null(w.FocusForTest.Placement); Assert.Equal(2,w.ChildCountForTest); Assert.False(w.CollapsedForTest(child.PlacementId)); }
            finally { w.Close(); }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task New_lineage_selects_root_and_selection_expands_only_its_children_without_collapsing_other_branches()
    {
        var sample = await IsolatedSample.CreateAsync(); using var db = sample.Database; var g = sample.GenealogyId; var l = sample.LineageId;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db));
        var children = new ChildApplication(new IsolatedChildStore(db));
        var expansion = new IsolatedExpansionStore(db);
        var search = new SearchLocationApplication(new IsolatedSearchLocationStore(db));
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"冯首节点",1));
        var child = await children.ExecuteAsync(new(Guid.NewGuid(),g,l,root.PersonId,root.PlacementId,RootNameMode.Named,"冯甲",0,2,1));
        var sibling = await children.ExecuteAsync(new(Guid.NewGuid(),g,l,root.PersonId,root.PlacementId,RootNameMode.Named,"冯乙",0,2,1));
        var grandchild = await children.ExecuteAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,RootNameMode.Named,"冯甲子",0,3,2));
        var great = await children.ExecuteAsync(new(Guid.NewGuid(),g,l,grandchild.PersonId,grandchild.PlacementId,RootNameMode.Named,"冯甲孙",0,4,3));
        await RunSta(async () =>
        {
            var w = new V1FirstRootWindow(roots,g,l,"冯",children,search:search,expansion:expansion); w.Show();
            try
            {
                await w.ReadyForTest;
                Assert.Equal(root.PlacementId,w.FocusForTest.Placement);
                Assert.False(w.CollapsedForTest(root.PlacementId)); Assert.True(w.CollapsedForTest(child.PlacementId));
                Assert.Equal(2,w.ChildCountForTest);
                await w.SelectCanvasPositionForTest(child.PersonId,child.PlacementId);
                Assert.Equal(child.PlacementId,w.FocusForTest.Placement); Assert.False(w.CollapsedForTest(child.PlacementId));
                Assert.True(w.CollapsedForTest(grandchild.PlacementId)); Assert.Equal(3,w.ChildCountForTest);
                await w.SelectCanvasPositionForTest(sibling.PersonId,sibling.PlacementId);
                Assert.False(w.CollapsedForTest(child.PlacementId)); Assert.Equal(3,w.ChildCountForTest);
                await w.SearchForTest("甲子"); await w.LocateSearchForTest(Assert.Single(w.SearchResultsForTest));
                Assert.Equal(grandchild.PlacementId,w.FocusForTest.Placement); Assert.False(w.CollapsedForTest(grandchild.PlacementId));
                Assert.Contains(w.CanvasForTest.Children.OfType<System.Windows.Controls.Border>(), x => x.Tag is ChildNode n && n.PlacementId==great.PlacementId);
            }
            finally { w.Close(); }
            var reopened = new V1FirstRootWindow(roots,g,l,"冯",children,search:search,expansion:expansion); reopened.Show();
            try { await reopened.ReadyForTest; Assert.False(reopened.CollapsedForTest(child.PlacementId)); Assert.False(reopened.CollapsedForTest(grandchild.PlacementId)); }
            finally { reopened.Close(); }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Expansion_preserves_draft_and_search_reopens_selected_path()
    {
        var (db, genealogy, lineage) = await CreateAsync(); using var owned = db;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db));
        var children = new ChildApplication(new IsolatedChildStore(db));
        var search = new SearchLocationApplication(new IsolatedSearchLocationStore(db));
        var expansion = new IsolatedExpansionStore(db);
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), genealogy, lineage, RootNameMode.Named, "冯虚构根", 1));
        var child = await children.ExecuteAsync(new(Guid.NewGuid(), genealogy, lineage, root.PersonId, root.PlacementId, RootNameMode.Named, "冯虚构子", 0, 2, 1));
        var grandchild = await children.ExecuteAsync(new(Guid.NewGuid(), genealogy, lineage, child.PersonId, child.PlacementId, RootNameMode.Named, "冯虚构孙", 0, 3, 2));
        await RunSta(async () =>
        {
            var window = new V1FirstRootWindow(roots, genealogy, lineage, "冯", children, search: search, expansion: expansion); window.Show();
            try
            {
                await window.ReadyForTest;
                var parentLine = window.CanvasForTest.Children.OfType<System.Windows.Shapes.Polyline>().Single(x => Equals(x.Tag, child.PlacementId));
                var parentToggle = window.CanvasForTest.Children.OfType<System.Windows.Controls.Button>().Single(x => Equals(x.Tag, root.PlacementId));
                Assert.Equal(parentLine.Points[1].X, System.Windows.Controls.Canvas.GetLeft(parentToggle) + parentToggle.Width / 2, 6);
                Assert.Equal(parentLine.Points[1].Y, System.Windows.Controls.Canvas.GetTop(parentToggle) + parentToggle.Height / 2, 6);
                await window.SelectForTest(grandchild.PersonId, grandchild.PlacementId);
                await window.ToggleExpansionForTest(root.PlacementId);
                Assert.Equal(root.PlacementId, window.FocusForTest.Placement);
                await window.ToggleExpansionForTest(root.PlacementId);
                await window.SelectForTest(root.PersonId, root.PlacementId);
                window.BeginChildForTest(); window.SetInputForTest("未完成");
                await window.ToggleExpansionForTest(child.PlacementId);
                Assert.True(window.CollapsedForTest(child.PlacementId));
                Assert.Equal("未完成", window.InputForTest); Assert.True(window.DraftAttachedForTest); Assert.True(window.DraftFocusedForTest);
                window.SetInputForTest("");
                await window.ToggleExpansionForTest(root.PlacementId);
                Assert.False(window.CollapsedForTest(root.PlacementId)); Assert.Equal("", window.InputForTest);
                window.CancelForTest();
                await window.ToggleExpansionForTest(root.PlacementId);
                Assert.True(window.CollapsedForTest(root.PlacementId));
                await window.SearchForTest("虚构孙");
                await window.LocateSearchForTest(Assert.Single(window.SearchResultsForTest));
                Assert.Equal(grandchild.PlacementId, window.FocusForTest.Placement);
                Assert.False(window.CollapsedForTest(root.PlacementId)); Assert.False(window.CollapsedForTest(child.PlacementId));
            }
            finally { if (window.InputForTest is not null) window.CancelForTest(); window.Close(); }
            var reopened = new V1FirstRootWindow(roots, genealogy, lineage, "冯", children, search: search, expansion: expansion); reopened.Show();
            try { await reopened.ReadyForTest; Assert.False(reopened.CollapsedForTest(root.PlacementId)); Assert.False(reopened.CollapsedForTest(child.PlacementId)); }
            finally { reopened.Close(); }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Tiao_child_draft_expands_original_branch_and_keeps_tiao_focus()
    {
        var (db, g, l) = await CreateAsync(); using var owned = db;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db)); var children = new ChildApplication(new IsolatedChildStore(db));
        var tiao = new TiaoApplication(new IsolatedTiaoStore(db)); var expansion = new IsolatedExpansionStore(db);
        var father = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "冯原父", 1));
        var child = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, father.PersonId, father.PlacementId, RootNameMode.Named, "冯祧子", 0, 2, 1));
        await children.ExecuteAsync(new(Guid.NewGuid(), g, l, child.PersonId, child.PlacementId, RootNameMode.Named, "冯原后代", 0, 3, 2));
        var other = Guid.NewGuid(); var otherPlace = Guid.NewGuid();
        await using (var c = db.OpenContext()) { var person = new Person(other, l, "冯祧父", PersonSex.Male); person.SetGeneration(1); c.People.Add(person); c.Placements.Add(new Placement(otherPlace, l, other)); await c.SaveChangesAsync(); }
        var preview = await tiao.PreviewAsync(g, l, child.PersonId, child.PlacementId, otherPlace);
        var created = await tiao.CreateAsync(new(Guid.NewGuid(), g, l, child.PersonId, child.PlacementId, otherPlace, Array.Empty<Guid>(), preview.Evidence));
        await RunSta(async () =>
        {
            var w = new V1FirstRootWindow(roots, g, l, "冯", children, tiao: tiao, expansion: expansion); w.Show();
            try
            {
                await w.ReadyForTest; await w.ToggleExpansionForTest(child.PlacementId); await w.ToggleExpansionForTest(father.PlacementId);
                await w.SelectForTest(child.PersonId, created.PlacementId);
                await w.BeginChildInputForTest();
                Assert.False(w.CollapsedForTest(father.PlacementId)); Assert.False(w.CollapsedForTest(child.PlacementId));
                Assert.Equal(created.PlacementId, w.FocusForTest.Placement); Assert.True(w.DraftAttachedForTest);
                w.CancelForTest(); Assert.False(w.CollapsedForTest(father.PlacementId)); Assert.False(w.CollapsedForTest(child.PlacementId));
                await w.BeginChildInputForTest(); w.SetInputForTest("新后代"); await w.ConfirmForTest();
                var newPlace = Assert.IsType<Guid>(w.FocusForTest.Placement);
                await using var c = db.OpenContext(); Assert.Equal(child.PlacementId, (await c.Placements.SingleAsync(x => x.Id == newPlace)).ParentPlacementId);
            }
            finally { if (w.InputForTest is not null) w.CancelForTest(); w.Close(); }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Search_does_not_navigate_when_expansion_save_fails()
    {
        var (db, g, l) = await CreateAsync(); using var owned = db;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db)); var children = new ChildApplication(new IsolatedChildStore(db));
        var search = new SearchLocationApplication(new IsolatedSearchLocationStore(db)); var expansion = new IsolatedExpansionStore(db);
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "冯父", 1));
        await children.ExecuteAsync(new(Guid.NewGuid(), g, l, root.PersonId, root.PlacementId, RootNameMode.Named, "冯隐藏子", 0, 2, 1));
        await RunSta(async () =>
        {
            var w = new V1FirstRootWindow(roots, g, l, "冯", children, search: search, expansion: expansion); w.Show();
            try
            {
                await w.ReadyForTest; await w.SelectForTest(root.PersonId, root.PlacementId); await w.ToggleExpansionForTest(root.PlacementId);
                await using (var c = db.OpenContext()) await c.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailExpansionUpdate BEFORE UPDATE ON ExpansionStates BEGIN SELECT RAISE(ABORT, 'injected'); END");
                await w.SearchForTest("隐藏子"); await w.LocateSearchForTest(Assert.Single(w.SearchResultsForTest));
                Assert.Equal(root.PlacementId, w.FocusForTest.Placement); Assert.True(w.CollapsedForTest(root.PlacementId));
                Assert.Contains("未保存", w.StatusForTest);
            }
            finally { w.Close(); }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Search_waits_for_unknown_expansion_receipt_and_then_continues()
    {
        var (db, g, l) = await CreateAsync(); using var owned = db;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db)); var children = new ChildApplication(new IsolatedChildStore(db));
        var search = new SearchLocationApplication(new IsolatedSearchLocationStore(db)); var expansion = new IsolatedExpansionStore(db);
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "冯父", 1));
        var child = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, root.PersonId, root.PlacementId, RootNameMode.Named, "冯待定位", 0, 2, 1));
        await RunSta(async () =>
        {
            var w = new V1FirstRootWindow(roots, g, l, "冯", children, search: search, expansion: expansion); w.Show();
            try
            {
                await w.ReadyForTest; await w.SelectForTest(root.PersonId, root.PlacementId); await w.ToggleExpansionForTest(root.PlacementId);
                expansion.AfterCommitForTest = () => { expansion.AfterCommitForTest = null; throw new IOException("响应丢失"); };
                expansion.BeforeReceiptForTest = () => throw new IOException("暂时无法核实");
                await w.SearchForTest("待定位"); await w.LocateSearchForTest(Assert.Single(w.SearchResultsForTest));
                Assert.True(w.ExpansionPendingForTest); Assert.Equal(root.PlacementId, w.FocusForTest.Placement);
                expansion.BeforeReceiptForTest = null;
                await w.RetryExpansionForTest();
                Assert.False(w.ExpansionPendingForTest); Assert.Equal(child.PlacementId, w.FocusForTest.Placement);
                Assert.False(w.CollapsedForTest(root.PlacementId));
            }
            finally { expansion.AfterCommitForTest = null; expansion.BeforeReceiptForTest = null; w.Close(); }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Unknown_unrelated_expansion_preserves_live_draft_and_focus()
    {
        var (db, g, l) = await CreateAsync(); using var owned = db;
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db)); var children = new ChildApplication(new IsolatedChildStore(db)); var expansion = new IsolatedExpansionStore(db);
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "冯父", 1));
        var child = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, root.PersonId, root.PlacementId, RootNameMode.Named, "冯子", 0, 2, 1));
        await children.ExecuteAsync(new(Guid.NewGuid(), g, l, child.PersonId, child.PlacementId, RootNameMode.Named, "冯孙", 0, 3, 2));
        await RunSta(async () =>
        {
            var w = new V1FirstRootWindow(roots, g, l, "冯", children, expansion: expansion); w.Show();
            try
            {
                await w.ReadyForTest; await w.SelectForTest(root.PersonId, root.PlacementId); w.BeginChildForTest(); w.SetInputForTest("草稿");
                expansion.AfterCommitForTest = () => { expansion.AfterCommitForTest = null; throw new IOException("响应丢失"); };
                expansion.BeforeReceiptForTest = () => throw new IOException("暂时无法核实");
                await w.ToggleExpansionForTest(child.PlacementId);
                Assert.True(w.ExpansionPendingForTest); Assert.Equal("草稿", w.InputForTest); Assert.True(w.DraftFocusedForTest);
                expansion.BeforeReceiptForTest = null; await w.RetryExpansionForTest();
                Assert.False(w.ExpansionPendingForTest); Assert.True(w.CollapsedForTest(child.PlacementId));
                Assert.Equal("草稿", w.InputForTest); Assert.True(w.DraftFocusedForTest); w.CancelForTest();
            }
            finally { expansion.AfterCommitForTest = null; expansion.BeforeReceiptForTest = null; if (w.ExpansionPendingForTest) await w.RetryExpansionForTest(); if (w.InputForTest is not null) w.CancelForTest(); w.Close(); }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Selecting_spouse_uses_spouse_identity_and_disables_owner_actions()
    {
        var sample=await IsolatedSample.CreateAsync(); using var db=sample.Database; var g=sample.GenealogyId; var l=sample.LineageId;
        var roots=new FirstRootApplication(new IsolatedFirstRootStore(db)); var children=new ChildApplication(new IsolatedChildStore(db));
        var spouses=new SpouseApplication(new IsolatedSpouseStore(db)); var profiles=new PersonProfileApplication(new IsolatedPersonProfileStore(db));
        var root=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"虚构父",1));
        var spouse=await spouses.AddAsync(new(Guid.NewGuid(),g,l,root.PersonId,root.PlacementId,RootNameMode.Named,"虚构配偶"));
        await RunSta(async()=>
        {
            var w=new V1FirstRootWindow(roots,g,l,"冯",children,spouses,profiles); w.Show();
            try
            {
                await w.ReadyForTest; await w.SelectForTest(root.PersonId,root.PlacementId);
                await w.SelectSpouseForTest(spouse.PersonId,root.PersonId,root.PlacementId);
                Assert.Equal(spouse.PersonId,w.SelectedSpouseForTest); Assert.False(w.CanAddChildForTest);
                w.BeginSpouseForTest(); Assert.Null(w.InputForTest);
                Assert.Contains("配偶姓名 / 性别",w.FamilyTextForTest);
                await w.EditProfileForTest("虚构配偶改名",PersonSex.Female);
                for(var i=0;i<500 && w.SelectedSpouseForTest!=spouse.PersonId;i++)await Task.Delay(10);
                Assert.Equal(spouse.PersonId,w.SelectedSpouseForTest);
                Assert.Equal("虚构配偶改名",(await profiles.ReadAsync(g,l,spouse.PersonId,root.PlacementId)).Name);
                await w.SelectForTest(root.PersonId,root.PlacementId); Assert.Null(w.SelectedSpouseForTest);
            }
            finally { w.Close(); }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Inline_archive_failure_preserves_input_and_blocks_navigation_until_saved()
    {
        var sample=await IsolatedSample.CreateAsync(); using var db=sample.Database; var g=sample.GenealogyId; var l=sample.LineageId;
        var roots=new FirstRootApplication(new IsolatedFirstRootStore(db)); var children=new ChildApplication(new IsolatedChildStore(db));
        var spouses=new SpouseApplication(new IsolatedSpouseStore(db)); var profiles=new PersonProfileApplication(new IsolatedPersonProfileStore(db));
        var archive=new PersonArchiveApplication(new IsolatedPersonArchiveStore(db));
        var root=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"虚构父",1));
        await RunSta(async()=>
        {
            var w=new V1FirstRootWindow(roots,g,l,"冯",children,spouses,profiles,archive:archive,portraits:new IsolatedPortraitStore(db)); w.Show();
            try
            {
                await w.ReadyForTest; await w.SelectForTest(root.PersonId,root.PlacementId);
                var editor=Assert.IsType<V1PersonArchiveEditor>(w.ArchiveEditorForTest);
                for(var i=0;i<500 && !editor.LoadedForTest;i++) await Task.Delay(10);
                Assert.True(editor.LoadedForTest);
                await using(var c=db.OpenContext()) await c.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailInlineArchive BEFORE INSERT ON PersonArchiveReceipts BEGIN SELECT RAISE(ABORT, 'injected'); END");
                editor.FieldForTest("birth_time").Text="虚构时间"; await editor.SaveForTest("birth_time");
                Assert.False(w.CanCloseForOwner()); Assert.Equal("虚构时间",editor.FieldForTest("birth_time").Text);
                await using(var c=db.OpenContext()) await c.Database.ExecuteSqlRawAsync("DROP TRIGGER FailInlineArchive");
                await editor.SaveForTest("birth_time"); Assert.True(w.CanCloseForOwner());
                Assert.Equal("虚构时间",Assert.Single(await archive.ReadAsync(g,l,root.PersonId,root.PlacementId),x=>x.Key=="birth_time").Value);
            }
            finally { w.Close(); }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Marriage_dialog_failed_save_keeps_input_for_retry()
    {
        var sample=await IsolatedSample.CreateAsync(); using var db=sample.Database; var g=sample.GenealogyId; var l=sample.LineageId;
        var roots=new FirstRootApplication(new IsolatedFirstRootStore(db));var spouses=new SpouseApplication(new IsolatedSpouseStore(db));
        var root=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"虚构父",1));
        var spouse=await spouses.AddAsync(new(Guid.NewGuid(),g,l,root.PersonId,root.PlacementId,RootNameMode.Named,"虚构配偶"));
        var store=new IsolatedMarriageDescriptionStore(db);
        await RunSta(async()=>
        {
            var dialog=new V1MarriageDescriptionDialog(store,g,l,root.PersonId,root.PlacementId,spouse.PersonId,spouse.UnionId,"虚构配偶",1);dialog.Show();
            try
            {
                for(var i=0;i<500 && !dialog.TitleForTest.IsEnabled;i++)await Task.Delay(10);
                Assert.True(dialog.TitleForTest.IsEnabled);
                await using(var c=db.OpenContext()) await c.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailMarriageDescription BEFORE INSERT ON MarriageDescriptionReceipt BEGIN SELECT RAISE(ABORT, 'injected'); END");
                dialog.TitleForTest.Text="虚构称谓";await dialog.SaveForTest();
                Assert.Contains("未保存",dialog.StatusForTest);Assert.Equal("虚构称谓",dialog.TitleForTest.Text);Assert.False(dialog.TitleForTest.IsReadOnly);
                await using(var c=db.OpenContext()) await c.Database.ExecuteSqlRawAsync("DROP TRIGGER FailMarriageDescription");
            }
            finally { dialog.Close(); }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Three_sections_and_recorded_position_fields_preserve_failed_edits()
    {
        var sample=await IsolatedSample.CreateAsync();using var db=sample.Database;var g=sample.GenealogyId;var l=sample.LineageId;
        var roots=new FirstRootApplication(new IsolatedFirstRootStore(db));var children=new ChildApplication(new IsolatedChildStore(db));
        var spouses=new SpouseApplication(new IsolatedSpouseStore(db));var profiles=new PersonProfileApplication(new IsolatedPersonProfileStore(db));
        var root=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"虚构父",1));
        var child=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,root.PersonId,root.PlacementId,RootNameMode.Named,"虚构子",0,2,1));
        var annotations=new IsolatedPlacementAnnotationStore(db);
        await RunSta(async()=>
        {
            var w=new V1FirstRootWindow(roots,g,l,"冯",children,spouses,profiles,annotations:annotations);w.Show();
            try
            {
                await w.ReadyForTest;await w.SelectForTest(child.PersonId,child.PlacementId);
                Assert.Equal(new[]{"本人信息","配偶信息","子女信息"},w.SectionTitlesForTest);
                var editor=Assert.IsType<V1PlacementAnnotationsEditor>(w.AnnotationEditorForTest);for(var i=0;i<500&&!editor.LoadedForTest;i++)await Task.Delay(10);Assert.True(editor.LoadedForTest);
                Assert.Equal("生子",editor.DisplayedChildLabelForTest);Assert.DoesNotContain(await annotations.ReadAsync(g,l,child.PersonId,child.PlacementId),x=>x.Key=="child_label");
                await using(var c=db.OpenContext()) await c.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailPlacementAnnotation BEFORE INSERT ON PlacementAnnotationReceipt BEGIN SELECT RAISE(ABORT, 'injected'); END");
                editor.FieldForTest("branch_text").Text="虚构一房";await editor.SaveForTest("branch_text");Assert.False(w.CanCloseForOwner());Assert.Equal("虚构一房",editor.FieldForTest("branch_text").Text);
                await using(var c=db.OpenContext()) await c.Database.ExecuteSqlRawAsync("DROP TRIGGER FailPlacementAnnotation");
                await editor.SaveForTest("branch_text");Assert.True(w.CanCloseForOwner());Assert.Equal("虚构一房",Assert.Single(await annotations.ReadAsync(g,l,child.PersonId,child.PlacementId),x=>x.Key=="branch_text").Value);
                editor.FieldForTest("child_label").Text="义子";await editor.SaveForTest("child_label");await w.SelectForTest(child.PersonId,child.PlacementId);
                editor=Assert.IsType<V1PlacementAnnotationsEditor>(w.AnnotationEditorForTest);for(var i=0;i<500&&!editor.LoadedForTest;i++)await Task.Delay(10);Assert.Equal("义子",editor.DisplayedChildLabelForTest);
            }
            finally { w.Close(); }
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Panel_width_switch_preserves_draft_and_applies_to_spouse()
    {
        var sample=await IsolatedSample.CreateAsync();using var db=sample.Database;var g=sample.GenealogyId;var l=sample.LineageId;
        var roots=new FirstRootApplication(new IsolatedFirstRootStore(db));var children=new ChildApplication(new IsolatedChildStore(db));
        var spouses=new SpouseApplication(new IsolatedSpouseStore(db));var profiles=new PersonProfileApplication(new IsolatedPersonProfileStore(db));
        var archive=new PersonArchiveApplication(new IsolatedPersonArchiveStore(db));
        var root=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"虚构父",1));
        var spouse=await spouses.AddAsync(new(Guid.NewGuid(),g,l,root.PersonId,root.PlacementId,RootNameMode.Named,"虚构配偶"));
        await RunSta(async()=>
        {
            var w=new V1FirstRootWindow(roots,g,l,"林",children,spouses,profiles,archive:archive,portraits:new IsolatedPortraitStore(db),marriageDescriptions:new IsolatedMarriageDescriptionStore(db));w.Show();
            try
            {
                await w.ReadyForTest;await w.SelectForTest(root.PersonId,root.PlacementId);
                var editor=Assert.IsType<V1PersonArchiveEditor>(w.ArchiveEditorForTest);
                for(var i=0;i<500&&!editor.LoadedForTest;i++)await Task.Delay(10);
                Assert.True(editor.LoadedForTest);Assert.False(editor.ExpandedForTest);
                Assert.Equal(new[]{"本人信息","配偶信息","子女信息"},w.SectionTitlesForTest);
                var mainScroll=Assert.IsType<System.Windows.Controls.ScrollViewer>(w.PersonDetailsScrollForTest);
                Assert.Equal(360,mainScroll.MaxHeight);
                editor.FieldForTest("birth_time").Text="虚构日期";
                w.SetPanelExpandedForTest(true);Assert.True(editor.ExpandedForTest);Assert.True(w.PanelWidthForTest>300);
                Assert.Equal("虚构日期",editor.FieldForTest("birth_time").Text);Assert.False(w.CanCloseForOwner());
                await editor.SaveForTest("birth_time");w.SetPanelExpandedForTest(false);
                Assert.False(editor.ExpandedForTest);Assert.Equal(300,w.PanelWidthForTest);
                w.SetPanelExpandedForTest(true);await w.SelectSpouseForTest(spouse.PersonId,root.PersonId,root.PlacementId);
                var spouseEditor=Assert.IsType<V1PersonArchiveEditor>(w.ArchiveEditorForTest);
                for(var i=0;i<500&&!spouseEditor.LoadedForTest;i++)await Task.Delay(10);
                Assert.True(spouseEditor.LoadedForTest);Assert.True(spouseEditor.ExpandedForTest);
                Assert.Equal(new[]{"本人信息"},w.SectionTitlesForTest);
                var spouseScroll=Assert.IsType<System.Windows.Controls.ScrollViewer>(w.PersonDetailsScrollForTest);
                Assert.NotSame(mainScroll,spouseScroll);Assert.Equal(470,spouseScroll.MaxHeight);
                Assert.NotNull(w.MarriageDescriptionButtonForTest);
                w.Width=760;w.Height=480;w.UpdateLayout();
                Assert.True(spouseScroll.ScrollableHeight>0);spouseScroll.ScrollToEnd();w.UpdateLayout();Assert.True(spouseScroll.VerticalOffset>0);
                w.SetPanelExpandedForTest(false);Assert.Equal(360,spouseScroll.MaxHeight);Assert.False(spouseEditor.ExpandedForTest);
                spouseEditor.FieldForTest("birth_time").Text="配偶虚构日期";await spouseEditor.SaveForTest("birth_time");
                Assert.Equal("配偶虚构日期",Assert.Single(await archive.ReadAsync(g,l,spouse.PersonId,root.PlacementId),x=>x.Key=="birth_time").Value);
                Assert.Equal("虚构日期",Assert.Single(await archive.ReadAsync(g,l,root.PersonId,root.PlacementId),x=>x.Key=="birth_time").Value);
            }
            finally{w.Close();}
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Inline_names_update_canvas_identity_and_reopen_for_person_and_spouse()
    {
        var sample=await IsolatedSample.CreateAsync();using var db=sample.Database;var g=sample.GenealogyId;var l=sample.LineageId;
        var roots=new FirstRootApplication(new IsolatedFirstRootStore(db));var children=new ChildApplication(new IsolatedChildStore(db));var spouses=new SpouseApplication(new IsolatedSpouseStore(db));var profiles=new PersonProfileApplication(new IsolatedPersonProfileStore(db));var archive=new PersonArchiveApplication(new IsolatedPersonArchiveStore(db));
        var root=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"旧人物",1));
        var child=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,root.PersonId,root.PlacementId,RootNameMode.Named,"旧子女",0,2,1));var spouse=await spouses.AddAsync(new(Guid.NewGuid(),g,l,root.PersonId,root.PlacementId,RootNameMode.Named,"旧配偶"));
        await archive.UpdateNameAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,"陈","景子","旧子女",0,0));
        await RunSta(async()=>
        {
            var w=new V1FirstRootWindow(roots,g,l,"林",children,spouses,profiles,archive:archive,portraits:new IsolatedPortraitStore(db));w.Show();
            try
            {
                await w.ReadyForTest;await w.SelectForTest(root.PersonId,root.PlacementId);var e=Assert.IsType<V1PersonArchiveEditor>(w.ArchiveEditorForTest);
                for(var i=0;i<500&&!e.LoadedForTest;i++)await Task.Delay(10);Assert.True(e.LoadedForTest);
                Assert.Equal("旧人物",e.FieldForTest("common_name").Text);Assert.True(e.FieldForTest("common_name").IsReadOnly);
                e.FieldForTest("recorded_surname").Text="陈";e.FieldForTest("genealogy_name").Text="景山";Assert.Equal("陈景山",e.FieldForTest("common_name").Text);
                await using(var c=db.OpenContext())await c.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailUnifiedNameUI BEFORE INSERT ON PersonArchiveReceipts BEGIN SELECT RAISE(ABORT, 'injected'); END");
                await e.SaveForTest("genealogy_name");Assert.False(w.CanCloseForOwner());Assert.Equal("陈景山",e.FieldForTest("common_name").Text);Assert.Equal("旧人物",(await profiles.ReadAsync(g,l,root.PersonId,root.PlacementId)).Name);
                await using(var c=db.OpenContext())await c.Database.ExecuteSqlRawAsync("DROP TRIGGER FailUnifiedNameUI");
                await e.SaveForTest("genealogy_name");
                Assert.Equal("陈景山",(await profiles.ReadAsync(g,l,root.PersonId,root.PlacementId)).Name);
                var rootCard=w.CanvasForTest.Children.OfType<System.Windows.Controls.Border>().Single(x=>x.Tag is RootNode n && n.PersonId==root.PersonId);
                Assert.Equal("景山",Assert.IsType<System.Windows.Controls.TextBlock>(rootCard.Child).Text);
                await w.SelectSpouseForTest(spouse.PersonId,root.PersonId,root.PlacementId);var s=Assert.IsType<V1PersonArchiveEditor>(w.ArchiveEditorForTest);
                for(var i=0;i<500&&!s.LoadedForTest;i++)await Task.Delay(10);Assert.True(s.LoadedForTest);
                s.FieldForTest("recorded_surname").Text="林";s.FieldForTest("genealogy_name").Text="婉";await s.SaveForTest("genealogy_name");Assert.Equal("林婉",(await profiles.ReadAsync(g,l,spouse.PersonId,root.PlacementId)).Name);
                var spouseCard=w.CanvasForTest.Children.OfType<System.Windows.Controls.Border>().Single(x=>x.Tag is SpouseNode n && n.PersonId==spouse.PersonId);
                Assert.Equal("林婉",Assert.IsType<System.Windows.Controls.TextBlock>(spouseCard.Child).Text);
                await w.ReloadForTest();
                rootCard=w.CanvasForTest.Children.OfType<System.Windows.Controls.Border>().Single(x=>x.Tag is RootNode n && n.PersonId==root.PersonId);
                Assert.Equal("景山",Assert.IsType<System.Windows.Controls.TextBlock>(rootCard.Child).Text);
                var childCard=w.CanvasForTest.Children.OfType<System.Windows.Controls.Border>().Single(x=>x.Tag is ChildNode n && n.PersonId==child.PersonId);
                Assert.Equal("景子",Assert.IsType<System.Windows.Controls.TextBlock>(childCard.Child).Text);
                await w.SelectForTest(root.PersonId,root.PlacementId);e=Assert.IsType<V1PersonArchiveEditor>(w.ArchiveEditorForTest);for(var i=0;i<500&&!e.LoadedForTest;i++)await Task.Delay(10);Assert.Equal("陈景山",e.FieldForTest("common_name").Text);
            }
            finally{w.Close();}
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Child_labels_default_to_the_actual_position_without_writing_annotations()
    {
        var sample=await IsolatedSample.CreateAsync();using var db=sample.Database;var g=sample.GenealogyId;var l=sample.LineageId;
        var roots=new FirstRootApplication(new IsolatedFirstRootStore(db));var children=new ChildApplication(new IsolatedChildStore(db));var spouses=new SpouseApplication(new IsolatedSpouseStore(db));var profiles=new PersonProfileApplication(new IsolatedPersonProfileStore(db));var annotations=new IsolatedPlacementAnnotationStore(db);var succession=new SuccessionApplication(new IsolatedSuccessionStore(db));var tiao=new TiaoApplication(new IsolatedTiaoStore(db));
        var father=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"虚构生父",1));var child=await children.ExecuteAsync(new(Guid.NewGuid(),g,l,father.PersonId,father.PlacementId,RootNameMode.Named,"虚构子",0,2,1));
        var heirParent=Guid.NewGuid();var heirPlace=Guid.NewGuid();var tiaoParent=Guid.NewGuid();var tiaoPlace=Guid.NewGuid();
        await using(var c=db.OpenContext()){var a=new Person(heirParent,l,"虚构嗣父",PersonSex.Male);a.SetGeneration(1);var b=new Person(tiaoParent,l,"虚构祧父",PersonSex.Male);b.SetGeneration(1);c.People.AddRange(a,b);c.Placements.AddRange(new Placement(heirPlace,l,heirParent),new Placement(tiaoPlace,l,tiaoParent));await c.SaveChangesAsync();}
        var sp=await succession.PreviewAsync(g,l,child.PersonId,child.PlacementId,heirPlace);var heir=await succession.CreateAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,heirPlace,sp.Evidence));
        var tp=await tiao.PreviewAsync(g,l,child.PersonId,child.PlacementId,tiaoPlace);var tiaoResult=await tiao.CreateAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,tiaoPlace,Array.Empty<Guid>(),tp.Evidence));
        await RunSta(async()=>
        {
            var w=new V1FirstRootWindow(roots,g,l,"冯",children,spouses,profiles,succession:succession,tiao:tiao,annotations:annotations);w.Show();
            try
            {
                await w.ReadyForTest;
                foreach(var (place,label) in new[]{(child.PlacementId,"生子"),(heir.HeirPlacementId,"嗣子"),(tiaoResult.PlacementId,"祧子")})
                {
                    await w.SelectForTest(child.PersonId,place);var e=Assert.IsType<V1PlacementAnnotationsEditor>(w.AnnotationEditorForTest);for(var i=0;i<500&&!e.LoadedForTest;i++)await Task.Delay(10);
                    Assert.True(e.LoadedForTest);Assert.Equal(label,e.DisplayedChildLabelForTest);Assert.DoesNotContain(await annotations.ReadAsync(g,l,child.PersonId,place),x=>x.Key=="child_label");
                }
            }
            finally{w.Close();}
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Legacy_aliases_are_visible_in_one_field_and_preserved_after_edit()
    {
        var sample=await IsolatedSample.CreateAsync();using var db=sample.Database;var g=sample.GenealogyId;var l=sample.LineageId;
        var roots=new FirstRootApplication(new IsolatedFirstRootStore(db));var spouses=new SpouseApplication(new IsolatedSpouseStore(db));var profiles=new PersonProfileApplication(new IsolatedPersonProfileStore(db));var archive=new PersonArchiveApplication(new IsolatedPersonArchiveStore(db));
        var root=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"虚构人物",1));
        await archive.UpdateAsync(new(Guid.NewGuid(),g,l,root.PersonId,root.PlacementId,"other_aliases","旧别名",0));
        await archive.UpdateAsync(new(Guid.NewGuid(),g,l,root.PersonId,root.PlacementId,"courtesy_name","虚构字",0));
        await RunSta(async()=>
        {
            var w=new V1FirstRootWindow(roots,g,l,"冯",spouses:spouses,profiles:profiles,archive:archive,portraits:new IsolatedPortraitStore(db));w.Show();
            try
            {
                await w.ReadyForTest;await w.SelectForTest(root.PersonId,root.PlacementId);var e=Assert.IsType<V1PersonArchiveEditor>(w.ArchiveEditorForTest);
                for(var i=0;i<500&&!e.LoadedForTest;i++)await Task.Delay(10);Assert.True(e.LoadedForTest);
                Assert.Contains("旧别名",e.FieldForTest("other_aliases").Text);Assert.Contains("字：虚构字",e.FieldForTest("other_aliases").Text);
                e.FieldForTest("other_aliases").Text += "\n新增别名";await e.SaveForTest("other_aliases");
                var rows=await archive.ReadAsync(g,l,root.PersonId,root.PlacementId);Assert.True(Assert.Single(rows,x=>x.Key=="other_aliases").LegacyAliasesMerged);Assert.Equal("虚构字",Assert.Single(rows,x=>x.Key=="courtesy_name").Value);
                await w.SelectForTest(root.PersonId,root.PlacementId);e=Assert.IsType<V1PersonArchiveEditor>(w.ArchiveEditorForTest);for(var i=0;i<500&&!e.LoadedForTest;i++)await Task.Delay(10);
                Assert.Equal(1,e.FieldForTest("other_aliases").Text.Split("字：虚构字").Length-1);Assert.Contains("新增别名",e.FieldForTest("other_aliases").Text);
            }
            finally{w.Close();}
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Portrait_picture_control_removes_only_the_fictional_portrait_reference()
    {
        var sample=await IsolatedSample.CreateAsync();using var db=sample.Database;var g=sample.GenealogyId;var l=sample.LineageId;
        var roots=new FirstRootApplication(new IsolatedFirstRootStore(db));var spouses=new SpouseApplication(new IsolatedSpouseStore(db));var profiles=new PersonProfileApplication(new IsolatedPersonProfileStore(db));var archive=new PersonArchiveApplication(new IsolatedPersonArchiveStore(db));var portraits=new IsolatedPortraitStore(db);
        var root=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"虚构人物",1));
        await RunSta(async()=>
        {
            var image=System.Windows.Media.Imaging.BitmapSource.Create(1,1,96,96,System.Windows.Media.PixelFormats.Bgra32,null,new byte[]{0,0,0,255},4);var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));using var stream=new MemoryStream();encoder.Save(stream);
            var token=await portraits.CopyAsync(stream.ToArray());await archive.UpdateAsync(new(Guid.NewGuid(),g,l,root.PersonId,root.PlacementId,"portrait",token,0));
            var w=new V1FirstRootWindow(roots,g,l,"冯",spouses:spouses,profiles:profiles,archive:archive,portraits:portraits);w.Show();
            try
            {
                await w.ReadyForTest;await w.SelectForTest(root.PersonId,root.PlacementId);var e=Assert.IsType<V1PersonArchiveEditor>(w.ArchiveEditorForTest);for(var i=0;i<500&&!e.LoadedForTest;i++)await Task.Delay(10);Assert.True(e.LoadedForTest);
                var choose=Assert.IsType<System.Windows.Controls.Button>(e.PhotoChooseForTest);Assert.IsType<System.Windows.Controls.Grid>(choose.Content);var clear=Assert.IsType<System.Windows.Controls.Button>(e.PhotoClearForTest);Assert.Equal("×",clear.Content);
                clear.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                for(var i=0;i<500 && Assert.Single(await archive.ReadAsync(g,l,root.PersonId,root.PlacementId),x=>x.Key=="portrait").Value!="";i++)await Task.Delay(10);
                Assert.Equal("",Assert.Single(await archive.ReadAsync(g,l,root.PersonId,root.PlacementId),x=>x.Key=="portrait").Value);Assert.NotEmpty(await portraits.ReadAsync(token));
            }
            finally{w.Close();}
        });
    }

    [Fact, Trait("Category", "UI")]
    public async Task Inline_sex_radio_buttons_save_through_profile_rules()
    {
        var sample=await IsolatedSample.CreateAsync();using var db=sample.Database;var g=sample.GenealogyId;var l=sample.LineageId;
        var roots=new FirstRootApplication(new IsolatedFirstRootStore(db));var spouses=new SpouseApplication(new IsolatedSpouseStore(db));var profiles=new PersonProfileApplication(new IsolatedPersonProfileStore(db));var archive=new PersonArchiveApplication(new IsolatedPersonArchiveStore(db));
        var root=await roots.ExecuteAsync(new(Guid.NewGuid(),g,l,RootNameMode.Named,"虚构人物",1));
        await RunSta(async()=>
        {
            var w=new V1FirstRootWindow(roots,g,l,"林",spouses:spouses,profiles:profiles,archive:archive,portraits:new IsolatedPortraitStore(db));w.Show();
            try
            {
                await w.ReadyForTest;await w.SelectForTest(root.PersonId,root.PlacementId);var e=Assert.IsType<V1PersonArchiveEditor>(w.ArchiveEditorForTest);
                for(var i=0;i<500&&!e.LoadedForTest;i++)await Task.Delay(10);Assert.True(e.LoadedForTest);
                var panel=Assert.IsAssignableFrom<System.Windows.Controls.Panel>(e.SexSelectorForTest);var radios=panel.Children.OfType<System.Windows.Controls.RadioButton>().ToArray();
                Assert.Equal(new[]{"男","女"},radios.Select(x=>x.Content.ToString()).ToArray());radios[1].IsChecked=true;
                for(var i=0;i<500&&(await profiles.ReadAsync(g,l,root.PersonId,root.PlacementId)).Sex!=PersonSex.Female;i++)await Task.Delay(10);
                Assert.Equal(PersonSex.Female,(await profiles.ReadAsync(g,l,root.PersonId,root.PlacementId)).Sex);
            }
            finally{w.Close();}
        });
    }

    private static async Task RunSta(Func<Task> action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => { var dispatcher = Dispatcher.CurrentDispatcher; dispatcher.BeginInvoke(async () => { try { await action(); done.SetResult(); } catch (Exception e) { done.SetException(e); } finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); } }); Dispatcher.Run(); });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); await done.Task.WaitAsync(TimeSpan.FromSeconds(30)); Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
    }
}
