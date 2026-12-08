using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.EntityFrameworkCore;
using PuJiang.V1.Application;
using PuJiang.V1.Persistence;
using ZupuPaiBan;
using ZupuPaiBan.Data;
using ZupuPaiBan.Infrastructure;
using ZupuPaiBan.Services;
using ZupuPaiBan.Views;
using Xunit;

namespace PuJiang.Tests;

internal static class V1OrdinaryDeleteReopenWorker
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? cls, string title);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint msg, IntPtr wParam, IntPtr lParam);
    private delegate bool EnumChildCallback(IntPtr child, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumChildCallback callback, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int max);

    private sealed record Ids(Guid Genealogy, Guid Lineage, Guid OtherLineage, Guid Root, Guid Target, Guid TargetPlace, Guid Sibling, Guid Keep, Guid KeepPlace, Guid Descendant, Guid Removed, Guid Spouse);

    internal static async Task<int> RunAsync(string root, string phase)
    {
        var fixture = new TestDatabase(root);
        Environment.SetEnvironmentVariable(AppDataPaths.TestRootEnvironmentVariable, root);
        var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var app = new App { ShutdownMode = ShutdownMode.OnMainWindowClose };
                var options = new DbContextOptionsBuilder<ZupuDbContext>().UseSqlite($"Data Source={fixture.DatabasePath};Pooling=False").Options;
                var main = new MainWindow(new TargetContextCoordinator(options), fixture.BackupDirectory, coordinateExit: true) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
                Exception? failure = null; bool verified = false;
                Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
                {
                    try
                    {
                        var workbench = new WorkbenchProfileWindow(new TargetContextCoordinator(options)) { Owner = main, IsolatedSampleProvider = ControlledFictionalSamples.OpenLatestOrCreateAsync };
                        workbench.Show(); await workbench.InitializeForTest(); await workbench.OpenV1SampleForTest();
                        var window = workbench.OwnedWindows.OfType<V1FirstRootWindow>().Single(); await window.ReadyForTest;
                        var sample = await ControlledFictionalSamples.OpenLatestOrCreateAsync(); using var db = sample.Database;
                        var g = sample.GenealogyId; var l = sample.LineageId;
                        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db));
                        var children = new ChildApplication(new IsolatedChildStore(db));
                        var spouses = new SpouseApplication(new IsolatedSpouseStore(db));
                        var lines = new LineageApplication(new IsolatedLineageStore(db));
                        var branch = new BranchApplication(new IsolatedBranchStore(db));
                        var path = Path.Combine(root, "ordinary-delete-ids.json");
                        var detached = phase.EndsWith("detach", StringComparison.Ordinal);
                        Ids ids;
                        if (phase.StartsWith("create-", StringComparison.Ordinal))
                        {
                            var r = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "虚构祖父", 1));
                            var target = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, r.PersonId, r.PlacementId, RootNameMode.Named, "虚构目标", 0, 2, 1));
                            var sibling = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, r.PersonId, r.PlacementId, RootNameMode.Named, "虚构兄妹", 0, 2, 1));
                            var spouse = await spouses.AddAsync(new(Guid.NewGuid(), g, l, target.PersonId, target.PlacementId, RootNameMode.Named, "虚构配偶"));
                            var spouseRevision = (await spouses.ReadSnapshotAsync(g, l, target.PersonId, target.PlacementId)).Revision;
                            var keep = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, target.PersonId, target.PlacementId, RootNameMode.Named, "虚构子甲", spouseRevision, 3, 2));
                            var removed = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, target.PersonId, target.PlacementId, RootNameMode.Named, "虚构子乙", spouseRevision, 3, 2));
                            var descendant = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, keep.PersonId, keep.PlacementId, RootNameMode.Named, "虚构孙", 0, 4, 3));
                            var other = await lines.CreateAsync(new(Guid.NewGuid(), g, "虚构其他谱", "家谱", "虚构地区", "虚构主题", "", ""));
                            await roots.ExecuteAsync(new(Guid.NewGuid(), g, other, RootNameMode.Named, "虚构谱外", 1));
                            ids = new(g, l, other, r.PersonId, target.PersonId, target.PlacementId, sibling.PersonId, keep.PersonId, keep.PlacementId, descendant.PersonId, removed.PersonId, spouse.PersonId);
                            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(ids));
                            await window.ReloadForTest();
                            if (detached) await window.DetachForTest(ids.Keep, ids.KeepPlace);
                            await Attempt(window, ids.Target, ids.TargetPlace, false, detached);
                            await using (var c = db.OpenContext())
                            {
                                Assert.True(await c.Placements.AnyAsync(x => x.Id == ids.TargetPlace));
                                Assert.True(await c.People.AnyAsync(x => x.Id == ids.Removed));
                                Assert.True(await c.SpouseUnions.AnyAsync(x => x.FatherId == ids.Target && x.SpouseId == ids.Spouse));
                            }
                            await Attempt(window, ids.Target, ids.TargetPlace, true, detached);
                        }
                        else ids = JsonSerializer.Deserialize<Ids>(await File.ReadAllTextAsync(path))!;

                        await using (var c = db.OpenContext())
                        {
                            Assert.False(await c.Placements.AnyAsync(x => x.Id == ids.TargetPlace));
                            Assert.True(await c.People.AnyAsync(x => x.Id == ids.Root));
                            Assert.True(await c.People.AnyAsync(x => x.Id == ids.Sibling));
                            Assert.True(await c.People.AnyAsync(x => x.LineageId == ids.OtherLineage && x.Name == "虚构谱外"));
                            Assert.False(await c.People.AnyAsync(x => x.Id == ids.Removed));
                            Assert.Equal(detached, await c.People.AnyAsync(x => x.Id == ids.Keep));
                            Assert.Equal(detached, await c.People.AnyAsync(x => x.Id == ids.Descendant));
                            Assert.Equal(detached, await c.People.AnyAsync(x => x.Id == ids.Target));
                            Assert.Equal(detached, await c.People.AnyAsync(x => x.Id == ids.Spouse));
                            if (detached)
                            {
                                Assert.Null((await c.Placements.SingleAsync(x => x.Id == ids.KeepPlace)).ParentPlacementId);
                                Assert.True(await c.BiologicalParents.AnyAsync(x => x.ChildId == ids.Keep && x.ParentId == ids.Target));
                                Assert.True(await c.BiologicalParents.AnyAsync(x => x.ChildId == ids.Keep && x.ParentId == ids.Spouse));
                            }
                        }
                        Console.WriteLine($"DELETE_REOPEN_OK {phase} {ids.Genealogy} {ids.Lineage} {ids.Target} {ids.TargetPlace} {ids.Keep} {ids.KeepPlace}");
                        verified = true; main.Close();
                    }
                    catch (Exception e) { failure = e; app.Shutdown(-1); }
                });
                app.Run(main);
                if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
                if (!verified) throw new InvalidOperationException("未完成删除重开验证。");
                done.TrySetResult(0);
            }
            catch (Exception e) { Console.Error.WriteLine(e); done.TrySetResult(1); }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); return await done.Task;
    }

    private static async Task Attempt(V1FirstRootWindow window, Guid person, Guid place, bool accept, bool detached)
    {
        await window.SelectForTest(person, place);
        var card = window.CanvasForTest.Children.OfType<Border>().Single(x => x.Tag is ChildNode n && n.PlacementId == place);
        var menu = Assert.IsType<ContextMenu>(card.ContextMenu);
        var item = menu.Items.OfType<MenuItem>().Single(x => Equals(x.Header, "删除此分支"));
        bool answered = false; string message = "";
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        timer.Tick += (_, _) =>
        {
            var dialog = FindWindow(null, "确认删除分支");
            if (answered || dialog == IntPtr.Zero) return;
            GetWindowThreadProcessId(dialog, out var pid); if (pid != (uint)Environment.ProcessId) return;
            var parts = new List<string>();
            EnumChildWindows(dialog, (child, _) => { var b = new StringBuilder(8192); GetWindowText(child, b, b.Capacity); if (b.Length > 0) parts.Add(b.ToString()); return true; }, IntPtr.Zero);
            message = string.Join("\n", parts); answered = true;
            PostMessage(dialog, 0x0111, (IntPtr)(accept ? 6 : 7), IntPtr.Zero);
        };
        timer.Start();
        try
        {
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            for (var i = 0; i < 1000 && !(answered && window.StatusForTest.Contains(accept ? "已保存" : "已取消")); i++) await Task.Delay(10);
            Assert.True(answered, $"确认框未出现：{window.StatusForTest}；焦点 {window.FocusForTest.Person}/{window.FocusForTest.Placement}"); Assert.Contains(accept ? "已保存" : "已取消", window.StatusForTest);
            Assert.Contains("虚构目标", message); Assert.Contains("虚构子乙", message); Assert.Contains("虚构配偶", message);
            if (detached) { Assert.DoesNotContain("虚构子甲", message); Assert.Contains("因保留关系而留存档案", message); }
            else { Assert.Contains("虚构子甲", message); Assert.Contains("虚构孙", message); }
            Assert.DoesNotContain("虚构兄妹", message);
        }
        finally { timer.Stop(); }
    }
}
