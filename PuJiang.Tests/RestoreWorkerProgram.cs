namespace PuJiang.Tests;

// 供集成测试作为独立进程运行；不允许附着正式用户数据目录。
internal static class RestoreWorkerProgram
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--aba-rename")
        {
            var isolated = new TestDatabase(args[1]);
            if (!Guid.TryParse(args[2], out var personId)) return 2;
            await using var context = isolated.CreateContext();
            var person = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(context.People, item => item.Id == personId);
            var originalName = person.Name;
            person.Name = originalName + "-临时";
            await context.SaveChangesAsync();
            person.Name = originalName;
            await context.SaveChangesAsync();
            return 0;
        }
        if (args.Length == 2 && args[0] == "--wpf-lifecycle")
            return await WpfLifecycleWorker.RunAsync(args[1]);
        if (args.Length == 2 && args[0] == "--wpf-target-relationship")
            return await WpfLifecycleWorker.RunTargetRelationshipEditingAsync(args[1]);
        if (args.Length == 2 && args[0] == "--wpf-scoped-candidate")
            return await WpfLifecycleWorker.RunScopedCandidateIntegrationAsync(args[1]);
        if (args.Length == 2 && args[0] == "--wpf-target-tree-editing")
            return await WpfLifecycleWorker.RunTargetTreeEditingAsync(args[1]);
        if (args.Length == 2 && args[0] == "--wpf-displayed")
            return await WpfDisplayedWorker.RunAsync(args[1]);
        if (args.Length == 3 && args[0] == "--lineage-perf")
            return await LineagePerformanceWorker.RunAsync(args[1], args[2] == "full");
        if (args.Length == 3 && args[0] == "--lineage-graph-perf")
            return await LineagePerformanceWorker.RunAsync(args[1], args[2] == "full", graph: true);
        if (args.Length == 3 && args[0] == "--lineage-shape-perf")
            return await LineageGraphShapeWorker.RunAsync(args[1], args[2]);
        if (args.Length == 2 && args[0] == "--wpf-inflight")
            return await WpfInflightWorker.RunAsync(args[1]);
        if (args.Length == 2 && args[0] == "--wpf-external-inflight")
            return await WpfInflightWorker.RunExternalAsync(args[1]);
        if (args.Length == 2 && args[0] == "--wpf-target-link-inflight")
            return await WpfInflightWorker.RunTargetLinkEditingAsync(args[1]);
        if (args.Length == 3 && args[0] == "--wpf-app-exit")
            return await WpfAppExitWorker.RunAsync(args[1], args[2]);
        if (args.Length == 3 && args[0] == "--v1-app-reopen")
            return await V1AppReopenWorker.RunAsync(args[1], args[2]);
        if (args.Length == 3 && args[0] == "--v1-delete-reopen")
            return await V1OrdinaryDeleteReopenWorker.RunAsync(args[1], args[2]);
        if (args.Length == 3 && args[0] == "--v1-birth-reopen")
            return await V1BirthReferenceReopenWorker.RunAsync(args[1], args[2]);
        if (args.Length == 3 && args[0] == "--v1-heir-tiao-reopen")
            return await V1HeirTiaoReopenWorker.RunAsync(args[1], args[2]);
        if (args.Length != 3) return 2;
        var target = new TestDatabase(args[0]);
        var sourceDirectory = new TestDatabase(args[1]);
        var package = Path.Combine(sourceDirectory.BackupDirectory, "source.zip");
        var prototype = new IsolatedRestorePrototype(target, () => Task.CompletedTask, stage =>
        {
            if (stage != args[2]) return;
            Console.WriteLine($"READY:{stage}");
            Console.Out.Flush();
            Console.ReadLine();
        });
        await prototype.RunAsync(package);
        return 0;
    }
}
