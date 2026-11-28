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

// Each phase starts and closes a real WPF application against a guarded test root.
internal static class V1BirthReferenceReopenWorker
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
                            var father = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "虚构甲", 1));
                            var child = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, father.PersonId, father.PlacementId, RootNameMode.Named, "虚构丙", 0, 2, 1));
                            await children.ExecuteAsync(new(Guid.NewGuid(), g, l, child.PersonId, child.PlacementId, RootNameMode.Named, "虚构后代", 0, 3, 2));
                            var heirFather = Guid.NewGuid(); var heirPlace = Guid.NewGuid(); var newFather = Guid.NewGuid(); var newPlace = Guid.NewGuid();
                            await using (var c = db.OpenContext()) { var a = new Person(heirFather, l, "虚构乙", PersonSex.Male); a.SetGeneration(1); var b = new Person(newFather, l, "虚构丁", PersonSex.Male); b.SetGeneration(3); c.People.AddRange(a,b); c.Placements.AddRange(new Placement(heirPlace,l,heirFather),new Placement(newPlace,l,newFather)); await c.SaveChangesAsync(); }
                            var succession = new SuccessionApplication(new IsolatedSuccessionStore(db)); var preview = await succession.PreviewAsync(g,l,child.PersonId,child.PlacementId,heirPlace);
                            await succession.CreateAsync(new(Guid.NewGuid(),g,l,child.PersonId,child.PlacementId,heirPlace,preview.Evidence));
                            await window.ReloadForTest(); await window.DetachForTest(child.PersonId,child.PlacementId);
                            if (!window.StatusForTest.Contains("已保存")) throw new InvalidOperationException(window.StatusForTest);
                        }
                        else
                        {
                            var allRoots=(await roots.ReadAsync(g,l)).Nodes; var allChildren=await children.ReadAsync(g,l);
                            var heir=allChildren.Single(x=>x.Name=="虚构丙" && x.PositionKind==ChildPositionKind.Succession);
                            var newFather=allRoots.Single(x=>x.Name=="虚构丁");
                            if (phase == "detached")
                            {
                                var birth=allRoots.Single(x=>x.PersonId==heir.PersonId && x.IsBirthReference);
                                if (!allChildren.Any(x=>x.Name=="虚构后代" && x.ParentPlacementId==heir.PlacementId)) throw new InvalidOperationException("嗣位未承接后代。");
                                await window.AttachForTest(birth.PersonId,birth.PlacementId,newFather.PlacementId);
                                if (!window.StatusForTest.Contains("已保存")) throw new InvalidOperationException(window.StatusForTest);
                            }
                            else if (phase == "attached")
                            {
                                if (!allChildren.Any(x=>x.PersonId==heir.PersonId && x.ParentPlacementId==newFather.PlacementId && x.PositionKind==ChildPositionKind.BirthReference)) throw new InvalidOperationException("出生引用未恢复。");
                                if (!allChildren.Any(x=>x.Name=="虚构后代" && x.ParentPlacementId==heir.PlacementId && x.Generation==5)) throw new InvalidOperationException("嗣位后代或世代未恢复。");
                                var info=await new SuccessionApplication(new IsolatedSuccessionStore(db)).ReadAsync(g,l,heir.PlacementId);
                                if (info?.BirthFatherName!="虚构丁") throw new InvalidOperationException("新生父未恢复。");
                            }
                            else throw new ArgumentException("未知测试阶段。");
                        }
                        Console.WriteLine($"D045_REOPEN_OK {phase} {g} {l}"); verified = true; main.Close();
                    }
                    catch (Exception error) { failure = error; app.Shutdown(-1); }
                });
                app.Run(main);
                if (failure is not null) throw failure;
                if (!verified) throw new InvalidOperationException("未完成独立样本重开验证。");
                completed.TrySetResult(0);
            }
            catch (Exception error) { Console.Error.WriteLine(error); completed.TrySetResult(1); }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); return await completed.Task;
    }
}
