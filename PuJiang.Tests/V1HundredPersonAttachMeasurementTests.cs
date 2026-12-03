using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ZupuPaiBan.Views;
using Microsoft.EntityFrameworkCore;
using PuJiang.V1.Application;
using PuJiang.V1.Persistence;
using Xunit;
using Xunit.Abstractions;

namespace PuJiang.Tests;

public sealed class V1HundredPersonAttachMeasurementTests(ITestOutputHelper output)
{
    [Fact, Trait("Category", "Performance")]
    public async Task Fictional_four_generation_tree_measures_three_attach_entries()
    {
        using var db = IsolatedTestDatabase.CreateNew(); var g = Guid.NewGuid(); var l = Guid.NewGuid();
        await using (var c = db.OpenContext()) { await c.Database.EnsureCreatedAsync(); c.Genealogies.Add(new(g, "虚构测量谱", "冯")); c.Lineages.Add(new(l, g, "虚构谱系")); await c.SaveChangesAsync(); }
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db));
        var children = new ChildApplication(new IsolatedChildStore(db));
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "虚构始祖", 1));
        var parents = new List<ChildCreated>(); var leaves = new List<ChildCreated>();
        for (var i = 0; i < 4; i++)
        {
            var branch = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, root.PersonId, root.PlacementId, RootNameMode.Named, $"虚构房{i}", 0, 2, 1));
            for (var j = 0; j < 4; j++)
            {
                var parent = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, branch.PersonId, branch.PlacementId, RootNameMode.Named, $"虚构父{i}{j}", 0, 3, 2));
                parents.Add(parent);
                for (var k = 0; k < 5; k++)
                    leaves.Add(await children.ExecuteAsync(new(Guid.NewGuid(), g, l, parent.PersonId, parent.PlacementId, RootNameMode.Named, k == 4 && j == 0 ? "虚构同名" : $"虚构子{i}{j}{k}", 0, 4, 3)));
            }
        }
        var spouses = new SpouseApplication(new IsolatedSpouseStore(db));
        await spouses.AddAsync(new(Guid.NewGuid(), g, l, parents[0].PersonId, parents[0].PlacementId, RootNameMode.Named, "虚构配偶甲"));
        await spouses.AddAsync(new(Guid.NewGuid(), g, l, parents[1].PersonId, parents[1].PlacementId, RootNameMode.Named, "虚构配偶乙"));
        var branchApp = new BranchApplication(new IsolatedBranchStore(db));
        var order = await new ChildOrderApplication(new IsolatedChildOrderStore(db)).ReadAsync(g, l, parents[0].PlacementId);
        await branchApp.DetachAsync(new(Guid.NewGuid(), g, l, leaves[0].PersonId, leaves[0].PlacementId, parents[0].PlacementId, order.Revision, order.Evidence));
        var succession = new SuccessionApplication(new IsolatedSuccessionStore(db)); var tiao = new TiaoApplication(new IsolatedTiaoStore(db));
        Assert.NotNull(await branchApp.PreviewAttachAsync(g, l, leaves[0].PersonId, leaves[0].PlacementId, parents[4].PlacementId));
        Assert.NotNull(await succession.PreviewAsync(g, l, leaves[1].PersonId, leaves[1].PlacementId, parents[4].PlacementId));
        Assert.NotNull(await tiao.PreviewAsync(g, l, leaves[2].PersonId, leaves[2].PlacementId, parents[4].PlacementId));
        await using (var c = db.OpenContext())
        {
            Assert.Equal(103, await c.People.CountAsync()); Assert.Equal(101, await c.Placements.CountAsync());
            Assert.Equal(100, await c.BiologicalParents.CountAsync(x => x.Role == PuJiang.Domain.ParentRole.Father));
            Assert.Equal(10, await c.BiologicalParents.CountAsync(x => x.Role == PuJiang.Domain.ParentRole.Mother));
            Assert.Equal(2, await c.SpouseUnions.CountAsync());
        }
        output.WriteLine("样本：103人（含2名配偶）、101位置、4代、4房、100生父及10生母关系；同名4人，普通来源已拆支，无已建嗣祧位置。");
        var search = new SearchLocationApplication(new IsolatedSearchLocationStore(db));
        foreach (var operation in new[] { "birth", "succession", "tiao" })
        {
            var source = operation == "birth" ? leaves[0] : operation == "succession" ? leaves[1] : leaves[2];
            foreach (var query in new[] { "", "虚构同名" })
            {
                for (var run = 0; run < 4; run++)
                {
                    var watch = Stopwatch.StartNew();
                    var rows = await search.SearchAttachCandidatesAsync(g, l, source.PersonId, operation, query);
                    var read = watch.Elapsed.TotalMilliseconds;
                    var evaluations = await AttachCandidateEvaluator.EvaluateAsync(rows, async (id, ct) =>
                    {
                        if (operation == "birth") await branchApp.PreviewAttachAsync(g, l, source.PersonId, source.PlacementId, id, ct);
                        else if (operation == "succession") await succession.PreviewAsync(g, l, source.PersonId, source.PlacementId, id, ct);
                        else await tiao.PreviewAsync(g, l, source.PersonId, source.PlacementId, id, ct);
                    });
                    var total = watch.Elapsed.TotalMilliseconds;
                    var available = evaluations.Count(x => x.Status == AttachCandidateStatus.Available);
                    var rejected = evaluations.Count(x => x.Status == AttachCandidateStatus.Rejected);
                    var unverified = evaluations.Count(x => x.Status == AttachCandidateStatus.Unverified);
                    Assert.Equal(query.Length == 0 ? (operation == "birth" ? 101 : 100) : 4, rows.Count);
                    Assert.True(available > 0); Assert.Equal(0, unverified);
                    if (query.Length == 0) { if (operation == "birth") Assert.Contains(rows, x => x.PersonId == parents[0].PersonId); else Assert.DoesNotContain(rows, x => x.PersonId == parents[0].PersonId); }
                    output.WriteLine($"{operation} 词={(query.Length == 0 ? "空" : "同名")} 轮次={(run == 0 ? "预热" : run.ToString())} 候选={rows.Count} 可选={available} 拒绝={rejected} 未核实={unverified} 读取={read:F1}ms 核实={total-read:F1}ms 合计={total:F1}ms");
                }
            }
        }
        await RunSta(async () =>
        {
            var window = new V1FirstRootWindow(roots, g, l, "虚构", children, spouses: spouses, branches: branchApp,
                succession: succession, tiao: tiao, search: search);
            window.Show();
            try
            {
                await window.ReadyForTest;
                foreach (var (label, source, header, title) in new[]
                {
                    ("普通", leaves[0], "挂接此分支", "选择新父亲"),
                    ("嗣继", leaves[1], "挂接为嗣子", "选择嗣父"),
                    ("祧继", leaves[2], "挂接为祧子", "选择祧父")
                })
                {
                    await window.SelectForTest(source.PersonId, source.PlacementId);
                    var card = window.CanvasForTest.Children.OfType<Border>().Single(x =>
                        x.Tag is RootNode r && r.PlacementId == source.PlacementId || x.Tag is ChildNode c && c.PlacementId == source.PlacementId);
                    var menu = Assert.IsType<ContextMenu>(card.ContextMenu).Items.OfType<MenuItem>().Single(x => Equals(x.Header, header));
                    Exception? failure = null; bool done = false; var watch = Stopwatch.StartNew();
                    var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
                    timer.Tick += async (_, _) =>
                    {
                        var picker = window.OwnedWindows.OfType<Window>().FirstOrDefault(x => x.Title == title);
                        if (picker?.Content is not DockPanel panel) return;
                        var list = panel.Children.OfType<ListBox>().Single();
                        if (!list.Items.OfType<ListBoxItem>().Any(x => x.IsEnabled)) return;
                        timer.Stop();
                        try
                        {
                            await picker.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                            var elapsed = watch.Elapsed.TotalMilliseconds;
                            var confirm = panel.Children.OfType<StackPanel>().Single(x => x.Orientation == Orientation.Horizontal).Children.OfType<Button>().Single(x => Equals(x.Tag, "AttachPreview"));
                            list.SelectedItem = list.Items.OfType<ListBoxItem>().First(x => x.IsEnabled);
                            Assert.True(confirm.IsEnabled); Assert.Equal(label == "普通" ? 101 : 100, list.Items.Count);
                            output.WriteLine($"WPF {label} 打开至Idle后可选择={elapsed:F1}ms 候选={list.Items.Count}；10ms轮询含调度延迟。");
                            done = true;
                        }
                        catch (Exception e) { failure = e; }
                        finally { picker.Close(); }
                    };
                    timer.Start();
                    try { menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Assert.Null(failure); Assert.True(done); }
                    finally { timer.Stop(); }
                }
            }
            finally { window.Close(); }
        });
        await using var verify = db.OpenContext(); Assert.Null((await verify.Placements.SingleAsync(x => x.Id == leaves[0].PlacementId)).ParentPlacementId);
    }
    private static async Task RunSta(Func<Task> action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => { var dispatcher = Dispatcher.CurrentDispatcher; dispatcher.BeginInvoke(async () => { try { await action(); done.SetResult(); } catch (Exception e) { done.SetException(e); } finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); } }); Dispatcher.Run(); });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); await done.Task.WaitAsync(TimeSpan.FromSeconds(90)); Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
    }
}
