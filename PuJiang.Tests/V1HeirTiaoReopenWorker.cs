using System.Windows;
using System.Windows.Threading;
using Microsoft.EntityFrameworkCore;
using PuJiang.Domain;
using PuJiang.V1.Application;
using PuJiang.V1.Persistence;
using ZupuPaiBan;
using ZupuPaiBan.Data;
using ZupuPaiBan.Infrastructure;
using ZupuPaiBan.Services;
using ZupuPaiBan.Views;

namespace PuJiang.Tests;

// Three real WPF application processes use the same guarded, newly-created test root.
internal static class V1HeirTiaoReopenWorker
{
    internal static async Task<int> RunAsync(string root, string phase)
    {
        var fixture = new TestDatabase(root);
        Environment.SetEnvironmentVariable(AppDataPaths.TestRootEnvironmentVariable, root);
        var completed = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var app = new App { ShutdownMode = ShutdownMode.OnMainWindowClose };
                var options = new DbContextOptionsBuilder<ZupuDbContext>().UseSqlite($"Data Source={fixture.DatabasePath};Pooling=False").Options;
                var coordinator = new TargetContextCoordinator(options);
                var main = new MainWindow(coordinator, fixture.BackupDirectory, coordinateExit: true) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
                Exception? failure = null; var verified = false;
                Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
                {
                    try
                    {
                        var workbench = new WorkbenchProfileWindow(coordinator) { Owner = main, IsolatedSampleProvider = ControlledFictionalSamples.OpenLatestOrCreateAsync }; workbench.Show();
                        await workbench.InitializeForTest(); await workbench.OpenV1SampleForTest();
                        var window = workbench.OwnedWindows.OfType<V1FirstRootWindow>().Single(); await window.ReadyForTest;
                        var sample = await ControlledFictionalSamples.OpenLatestOrCreateAsync(); using var db = sample.Database;
                        var g = sample.GenealogyId; var l = sample.LineageId;
                        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db)); var children = new ChildApplication(new IsolatedChildStore(db));
                        if (phase == "create")
                        {
                            var father = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "虚构生父", 1));
                            var child = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, father.PersonId, father.PlacementId, RootNameMode.Named, "虚构子", 0, 2, 1));
                            await children.ExecuteAsync(new(Guid.NewGuid(), g, l, child.PersonId, child.PlacementId, RootNameMode.Named, "虚构后代", 0, 3, 2));
                            var heirFather = Guid.NewGuid(); var heirPlace = Guid.NewGuid(); var tiaoFather = Guid.NewGuid(); var tiaoPlace = Guid.NewGuid();
                            await using (var c = db.OpenContext()) { var a = new Person(heirFather, l, "虚构嗣父", PersonSex.Male); a.SetGeneration(1); var b = new Person(tiaoFather, l, "虚构祧父", PersonSex.Male); b.SetGeneration(1); c.People.AddRange(a, b); c.Placements.AddRange(new Placement(heirPlace, l, heirFather), new Placement(tiaoPlace, l, tiaoFather)); await c.SaveChangesAsync(); }
                            var succession = new SuccessionApplication(new IsolatedSuccessionStore(db)); var sp = await succession.PreviewAsync(g, l, child.PersonId, child.PlacementId, heirPlace);
                            await succession.CreateAsync(new(Guid.NewGuid(), g, l, child.PersonId, child.PlacementId, heirPlace, sp.Evidence));
                            var tiao = new TiaoApplication(new IsolatedTiaoStore(db)); var tp = await tiao.PreviewAsync(g, l, child.PersonId, child.PlacementId, tiaoPlace);
                            await tiao.CreateAsync(new(Guid.NewGuid(), g, l, child.PersonId, child.PlacementId, tiaoPlace, Array.Empty<Guid>(), tp.Evidence));
                            await window.ReloadForTest();
                        }
                        else
                        {
                            var nodes = await children.ReadAsync(g, l);
                            var birth = nodes.Single(x => x.Name == "虚构子" && (x.PositionKind == ChildPositionKind.BirthReference || x.PositionKind == ChildPositionKind.Ordinary));
                            var reference = nodes.Single(x => x.Name == "虚构子" && x.PositionKind == ChildPositionKind.Tiao);
                            if (phase == "delete")
                            {
                                var heir = nodes.Single(x => x.Name == "虚构子" && x.PositionKind == ChildPositionKind.Succession);
                                if (!nodes.Any(x => x.Name == "虚构后代" && x.ParentPlacementId == heir.PlacementId)) throw new InvalidOperationException("嗣位后代未恢复。");
                                var branches = new BranchApplication(new IsolatedBranchStore(db)); var preview = await branches.PreviewDeleteAsync(g, l, heir.PersonId, heir.PlacementId);
                                await branches.DeleteAsync(new(Guid.NewGuid(), g, l, heir.PersonId, heir.PlacementId, preview.Evidence));
                                await window.ReloadForTest();
                            }
                            else if (phase == "reopen")
                            {
                                var info = await new TiaoApplication(new IsolatedTiaoStore(db)).ReadAsync(g, l, reference.PlacementId);
                                if (info?.SourcePlacementId != birth.PlacementId || info.BirthFatherName != "虚构生父" || nodes.Any(x => x.Name == "虚构后代")) throw new InvalidOperationException("承接切换或父母事实未恢复。");
                                await window.SelectForTest(reference.PersonId, reference.PlacementId);
                                if (!window.FamilyTextForTest.Contains("生父：虚构生父")) throw new InvalidOperationException(window.FamilyTextForTest);
                            }
                            else throw new ArgumentException("未知测试阶段。");
                        }
                        Console.WriteLine($"D046_REOPEN_OK {phase} {g} {l}"); verified = true; main.Close();
                    }
                    catch (Exception error) { failure = error; app.Shutdown(-1); }
                });
                app.Run(main); if (failure is not null) throw failure;
                if (!verified) throw new InvalidOperationException("未完成 D-046 工作台重开验证。");
                completed.TrySetResult(0);
            }
            catch (Exception error) { Console.Error.WriteLine(error); completed.TrySetResult(1); }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); return await completed.Task;
    }
}
