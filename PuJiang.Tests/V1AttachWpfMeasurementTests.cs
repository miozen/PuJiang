using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.EntityFrameworkCore;
using PuJiang.Domain;
using PuJiang.V1.Application;
using PuJiang.V1.Persistence;
using Xunit;
using Xunit.Abstractions;
using ZupuPaiBan.Views;

namespace PuJiang.Tests;

public sealed class V1AttachWpfMeasurementTests(ITestOutputHelper output)
{
    [Fact, Trait("Category", "Performance"), Trait("Category", "UI")]
    public async Task Picker_timing_boundaries_and_dispatcher_probe_can_be_observed()
    {
        using var db = IsolatedTestDatabase.CreateNew(); var g = Guid.NewGuid(); var l = Guid.NewGuid();
        await using (var c = db.OpenContext()) { await c.Database.EnsureCreatedAsync(); c.Genealogies.Add(new(g, "虚构", "冯")); c.Lineages.Add(new(l, g, "虚构")); await c.SaveChangesAsync(); }
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db)); var children = new ChildApplication(new IsolatedChildStore(db));
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "虚构始祖", 1));
        ChildCreated? source = null; ChildCreated? sourceParent = null;
        for (var i = 0; i < 3; i++)
        {
            var parent = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, root.PersonId, root.PlacementId, RootNameMode.Named, $"虚构房{i}", 0, 2, 1));
            for (var j = 0; j < 3; j++)
            {
                var child = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, parent.PersonId, parent.PlacementId, RootNameMode.Named, $"虚构子{i}{j}", 0, 3, 2));
                if (i == 0 && j == 0) { source = child; sourceParent = parent; }
            }
        }
        Assert.NotNull(source); Assert.NotNull(sourceParent);
        var branches = new BranchApplication(new IsolatedBranchStore(db));
        var rank = await new ChildOrderApplication(new IsolatedChildOrderStore(db)).ReadAsync(g, l, sourceParent.PlacementId);
        await branches.DetachAsync(new(Guid.NewGuid(), g, l, source.PersonId, source.PlacementId, sourceParent.PlacementId, rank.Revision, rank.Evidence));
        await RunSta(async () =>
        {
            var window = new V1FirstRootWindow(roots, g, l, "虚构", children, spouses: new SpouseApplication(new IsolatedSpouseStore(db)), branches: branches, search: new SearchLocationApplication(new IsolatedSearchLocationStore(db))); window.Show();
            try
            {
                await window.ReadyForTest; await window.SelectForTest(source.PersonId, source.PlacementId);
                var card = window.CanvasForTest.Children.OfType<Border>().Single(x => x.Tag is RootNode n && n.PlacementId == source.PlacementId);
                var menu = Assert.IsType<ContextMenu>(card.ContextMenu).Items.OfType<MenuItem>().Single(x => Equals(x.Header, "挂接此分支"));
                Exception? failure = null; bool finished = false;
                var monitor = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
                monitor.Tick += async (_, _) =>
                {
                    var picker = window.OwnedWindows.OfType<Window>().FirstOrDefault(x => x.Title == "选择新父亲");
                    if (picker?.Content is not DockPanel panel) return;
                    var list = panel.Children.OfType<ListBox>().Single();
                    if (!list.Items.OfType<ListBoxItem>().Any(x => x.IsEnabled)) return;
                    monitor.Stop();
                    try
                    {
                        var top = panel.Children.OfType<StackPanel>().Single(x => x.Orientation == Orientation.Vertical);
                        var query = top.Children.OfType<TextBox>().Single(); var message = top.Children.OfType<TextBlock>().Last();
                        var confirm = panel.Children.OfType<StackPanel>().Single(x => x.Orientation == Orientation.Horizontal).Children.OfType<Button>().Single(x => Equals(x.Tag, "AttachPreview"));
                        var change = DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));
                        for (var run = 0; run < 9; run++)
                        {
                            var probeEnabled = run > 0 && (run % 4 == 2 || run % 4 == 3); var watch = Stopwatch.StartNew();
                            double? loadingSet = null, loadingRender = null, readySet = null; var renderSawLoading = false;
                            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                            EventHandler handler = (_, _) =>
                            {
                                if (message.Text.StartsWith("正在读取"))
                                {
                                    loadingSet = watch.Elapsed.TotalMilliseconds;
                                    _ = picker.Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() => { if (message.Text.StartsWith("正在读取")) { renderSawLoading = true; loadingRender = watch.Elapsed.TotalMilliseconds; } }));
                                }
                                else if (message.Text.StartsWith("请选择")) { readySet = watch.Elapsed.TotalMilliseconds; ready.TrySetResult(); }
                            };
                            change.AddValueChanged(message, handler);
                            var ticks = new List<double>(); var last = watch.Elapsed.TotalMilliseconds;
                            var probe = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(10) };
                            probe.Tick += (_, _) => { var now = watch.Elapsed.TotalMilliseconds; ticks.Add(now - last - 10); last = now; };
                            try
                            {
                                if (probeEnabled) probe.Start();
                                query.Text = run % 2 == 0 ? "虚构" : "";
                                await ready.Task.WaitAsync(TimeSpan.FromSeconds(20));
                                await picker.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                                var idle = watch.Elapsed.TotalMilliseconds;
                                var target = list.Items.OfType<ListBoxItem>().First(x => x.IsEnabled); list.SelectedItem = target;
                                Assert.True(confirm.IsEnabled); Assert.Equal(13, list.Items.Count);
                                Assert.NotNull(loadingSet); Assert.NotNull(readySet);
                                output.WriteLine($"轮次={run} 模式={(run == 0 ? "预热" : probeEnabled ? "探针" : "对照")} 提示赋值={loadingSet:F1}ms 提示Render={(renderSawLoading ? $"{loadingRender:F1}ms" : "未观察到")} 结果赋值={readySet:F1}ms Idle可选择={idle:F1}ms 探针次数={ticks.Count} 最大调度延迟={(ticks.Count == 0 ? "无" : $"{ticks.Max():F1}ms")}");
                            }
                            finally { probe.Stop(); change.RemoveValueChanged(message, handler); }
                        }
                        if (Environment.GetEnvironmentVariable("PUJIANG_CAPTURE_WPF") == "1")
                        {
                            for (var i = 0; i < 100; i++)
                            {
                                query.Text = i % 2 == 0 ? "虚构" : "";
                                await Task.Delay(400);
                            }
                        }
                        finished = true;
                    }
                    catch (Exception e) { failure = e; }
                    finally { picker.Close(); }
                };
                monitor.Start();
                try { menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Assert.Null(failure); Assert.True(finished); }
                finally { monitor.Stop(); }
            }
            finally { window.Close(); }
        });
        await using var verify = db.OpenContext(); Assert.Null((await verify.Placements.SingleAsync(x => x.Id == source.PlacementId)).ParentPlacementId);
    }

    private static async Task RunSta(Func<Task> action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => { var dispatcher = Dispatcher.CurrentDispatcher; dispatcher.BeginInvoke(async () => { try { await action(); done.SetResult(); } catch (Exception e) { done.SetException(e); } finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); } }); Dispatcher.Run(); });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); await done.Task.WaitAsync(TimeSpan.FromSeconds(90)); Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
    }
}
