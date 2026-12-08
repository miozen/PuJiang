using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Microsoft.EntityFrameworkCore;
using PuJiang.V1.Application;
using PuJiang.V1.Persistence;
using ZupuPaiBan;
using ZupuPaiBan.Data;
using ZupuPaiBan.Infrastructure;
using ZupuPaiBan.Services;
using ZupuPaiBan.Views;

namespace PuJiang.Tests;

// Each invocation runs the actual WPF App startup and normal shutdown in its own process.
internal static class V1AppReopenWorker
{
    public static async Task<int> RunAsync(string root, string phase)
    {
        var fixture = new TestDatabase(root); // refuses non-test paths
        Environment.SetEnvironmentVariable(AppDataPaths.TestRootEnvironmentVariable, root);
        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var app = new App { ShutdownMode = ShutdownMode.OnMainWindowClose };
                var options = new DbContextOptionsBuilder<ZupuDbContext>().UseSqlite($"Data Source={fixture.DatabasePath};Pooling=False").Options;
                var main = new MainWindow(new TargetContextCoordinator(options), fixture.BackupDirectory, coordinateExit: true)
                    { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
                Exception? failure = null; var verified = false;
                Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
                {
                    try
                    {
                        typeof(MainWindow).GetMethod("WorkbenchProfile_Click", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, new object?[] { main, new RoutedEventArgs() });
                        var workbench = main.OwnedWindows.OfType<WorkbenchProfileWindow>().Single();
                        await workbench.InitializeForTest(); await workbench.OpenV1SampleForTest();
                        var window = workbench.OwnedWindows.OfType<V1FirstRootWindow>().Single(); await window.ReadyForTest;
                        var sample = await ControlledFictionalSamples.OpenLatestOrCreateAsync();
                        var lineages = new LineageApplication(new IsolatedLineageStore(sample.Database));
                        var roots = new FirstRootApplication(new IsolatedFirstRootStore(sample.Database));
                        if (phase != "create" && Math.Abs(window.ViewportScaleForTest - 1.4) > 0.001)
                            throw new InvalidOperationException("应用重开后第一谱缩放未恢复。");
                        if (phase == "create")
                        {
                            window.BeginForTest(); window.SetGenerationForTest("1"); window.SetInputForTest("甲"); await window.ConfirmForTest();
                            if (window.NodeCountForTest != 1) throw new InvalidOperationException("第一谱首节点未显示。");
                            var second = await lineages.CreateAsync(new(Guid.NewGuid(), sample.GenealogyId, "虚构第二谱", "家谱", "虚构地区", "虚构主题", "", ""));
                            var secondRoot = await roots.ExecuteAsync(new(Guid.NewGuid(), sample.GenealogyId, second, RootNameMode.Named, "冯乙", 2));
                            var childApp = new ChildApplication(new IsolatedChildStore(sample.Database));
                            var secondChild = await childApp.ExecuteAsync(new(Guid.NewGuid(), sample.GenealogyId, second, secondRoot.PersonId, secondRoot.PlacementId, RootNameMode.Named, "冯虚构子", 0, 3, 2));
                            await childApp.ExecuteAsync(new(Guid.NewGuid(), sample.GenealogyId, second, secondChild.PersonId, secondChild.PlacementId, RootNameMode.Named, "冯虚构孙", 0, 4, 3));
                            await childApp.ExecuteAsync(new(Guid.NewGuid(), sample.GenealogyId, second, secondRoot.PersonId, secondRoot.PlacementId, RootNameMode.Named, "冯虚构目标", 0, 3, 2));
                        }
                        var list = await lineages.ListAsync(sample.GenealogyId);
                        if (list.Count != 2) throw new InvalidOperationException("没有读取到两条谱系。");
                        var secondId = list.Single(x => x.Name == "虚构第二谱").Id;
                        await window.SwitchLineageForTest(secondId);
                        if (!window.HomeVisibleForTest || !window.HomeTextForTest.Contains("人物总数：4")) throw new InvalidOperationException("第二谱首页异常。");
                        var secondRoots = await roots.ReadAsync(sample.GenealogyId, secondId);
                        if (secondRoots.Nodes.Single().Name != "冯乙") throw new InvalidOperationException("第二谱首节点异常。");
                        await window.EnterCanvasForTest(secondRoots.Nodes.Single());
                        if (phase != "create" && Math.Abs(window.ViewportScaleForTest - 1.6) > 0.001)
                            throw new InvalidOperationException("应用重开后第二谱缩放未恢复。");
                        if (window.FocusForTest.Person != secondRoots.Nodes.Single().PersonId) throw new InvalidOperationException("第二谱焦点异常。");
                        var secondChildNode = (await new ChildApplication(new IsolatedChildStore(sample.Database)).ReadAsync(sample.GenealogyId, secondId)).Single(x => x.Name == "冯虚构子");
                        if (phase == "create")
                        {
                            await window.ToggleExpansionForTest(secondRoots.Nodes.Single().PlacementId);
                            await window.SearchForTest("虚构子");
                            await window.LocateSearchForTest(window.SearchResultsForTest.Single());
                            await window.ToggleExpansionForTest(secondChildNode.PlacementId);
                            window.SetViewportForTest(1.6, 0); window.CaptureViewportForTest();
                        }
                        if (window.CollapsedForTest(secondRoots.Nodes.Single().PlacementId) || !window.CollapsedForTest(secondChildNode.PlacementId)) throw new InvalidOperationException("重开后自动展开或折叠状态未恢复。");
                        var allChildren = await new ChildApplication(new IsolatedChildStore(sample.Database)).ReadAsync(sample.GenealogyId, secondId);
                        var grandchild = allChildren.Single(x => x.Name == "冯虚构孙");
                        var target = allChildren.Single(x => x.Name == "冯虚构目标");
                        if (phase == "create")
                        {
                            await window.SearchForTest("虚构孙");
                            await window.LocateSearchForTest(window.SearchResultsForTest.Single());
                            if (window.FocusForTest.Person != grandchild.PersonId || window.FocusForTest.Placement != grandchild.PlacementId) throw new InvalidOperationException("搜索定位身份异常。");
                            var editor = window.ArchiveEditorForTest as V1PersonArchiveEditor ?? throw new InvalidOperationException("未打开人物档案。");
                            for (var i = 0; i < 500 && !editor.LoadedForTest; i++) await Task.Delay(10);
                            if (!editor.LoadedForTest) throw new InvalidOperationException("人物档案加载超时。");
                            editor.FieldForTest("birth_time").Text = "虚构生年原文";
                            await editor.SaveForTest("birth_time");
                            await window.DetachForTest(grandchild.PersonId, grandchild.PlacementId);
                            if (!window.StatusForTest.Contains("已保存")) throw new InvalidOperationException("拆支未保存：" + window.StatusForTest);
                            await window.AttachForTest(grandchild.PersonId, grandchild.PlacementId, target.PlacementId);
                            if (!window.StatusForTest.Contains("已保存")) throw new InvalidOperationException("挂接未保存：" + window.StatusForTest);
                            if (!window.CollapsedForTest(secondChildNode.PlacementId)) await window.ToggleExpansionForTest(secondChildNode.PlacementId);
                        }
                        else
                        {
                            if (grandchild.ParentPlacementId != target.PlacementId) throw new InvalidOperationException("重开后挂接位置异常。");
                            var archive = await new PersonArchiveApplication(new IsolatedPersonArchiveStore(sample.Database)).ReadAsync(sample.GenealogyId, secondId, grandchild.PersonId, grandchild.PlacementId);
                            if (archive.Single(x => x.Key == "birth_time").Value != "虚构生年原文") throw new InvalidOperationException("重开后人物资料异常。");
                            await window.SearchForTest("虚构孙");
                            await window.LocateSearchForTest(window.SearchResultsForTest.Single());
                            if (window.FocusForTest.Person != grandchild.PersonId || window.FocusForTest.Placement != grandchild.PlacementId) throw new InvalidOperationException("重开后搜索定位身份异常。");
                        }
                        await window.SwitchLineageForTest(sample.LineageId);
                        if (!window.HomeTextForTest.Contains("人物总数：1")) throw new InvalidOperationException("第一谱首页异常。");
                        var firstRoots = await roots.ReadAsync(sample.GenealogyId, sample.LineageId);
                        if (firstRoots.Nodes.Single().Name != "冯甲") throw new InvalidOperationException("第一谱首节点异常。");
                        if (phase == "create")
                        {
                            await window.EnterCanvasForTest(firstRoots.Nodes.Single());
                            window.SetViewportForTest(1.4, 0); window.CaptureViewportForTest();
                        }
                        Console.WriteLine($"V1_REOPEN_OK {phase} {sample.GenealogyId} {sample.LineageId} {secondId} {grandchild.PersonId} {grandchild.PlacementId} {target.PlacementId}");
                        verified = true; main.Close();
                    }
                    catch (Exception e) { failure = e; app.Shutdown(-1); }
                });
                app.Run(main);
                if (failure is not null) throw failure;
                if (!verified) throw new InvalidOperationException("未完成应用退出前验证。");
                completion.TrySetResult(0);
            }
            catch (Exception e) { Console.Error.WriteLine(e); completion.TrySetResult(1); }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); return await completion.Task;
    }
}
