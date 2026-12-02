using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using PuJiang.Domain;
using PuJiang.V1.Application;
using PuJiang.V1.Persistence;
using Xunit;
using Xunit.Abstractions;

namespace PuJiang.Tests;

public sealed class V1AttachMeasurementFeasibilityTests(ITestOutputHelper output)
{
    [Fact, Trait("Category", "Performance")]
    public async Task Small_fictional_tree_measures_candidate_read_and_validation_separately()
    {
        using var db = IsolatedTestDatabase.CreateNew();
        var g = Guid.NewGuid(); var l = Guid.NewGuid();
        await using (var c = db.OpenContext())
        {
            await c.Database.EnsureCreatedAsync();
            c.Genealogies.Add(new(g, "虚构测量谱", "冯")); c.Lineages.Add(new(l, g, "虚构测量支"));
            await c.SaveChangesAsync();
        }
        var roots = new FirstRootApplication(new IsolatedFirstRootStore(db));
        var children = new ChildApplication(new IsolatedChildStore(db));
        var root = await roots.ExecuteAsync(new(Guid.NewGuid(), g, l, RootNameMode.Named, "虚构始祖", 1));
        var branches = new List<ChildCreated>(); var descendants = new List<ChildCreated>();
        for (var i = 0; i < 3; i++)
        {
            var parent = await children.ExecuteAsync(new(Guid.NewGuid(), g, l, root.PersonId, root.PlacementId, RootNameMode.Named, $"虚构房{i}", 0, 2, 1));
            branches.Add(parent);
            for (var j = 0; j < 3; j++)
                descendants.Add(await children.ExecuteAsync(new(Guid.NewGuid(), g, l, parent.PersonId, parent.PlacementId, RootNameMode.Named, j == 0 ? "虚构同名" : $"虚构子{i}{j}", 0, 3, 2)));
        }
        await new SpouseApplication(new IsolatedSpouseStore(db)).AddAsync(new(Guid.NewGuid(), g, l, branches[0].PersonId, branches[0].PlacementId, RootNameMode.Named, "虚构配偶"));
        var branchApp = new BranchApplication(new IsolatedBranchStore(db));
        var rank = await new ChildOrderApplication(new IsolatedChildOrderStore(db)).ReadAsync(g, l, branches[0].PlacementId);
        var detached = descendants[0];
        await branchApp.DetachAsync(new(Guid.NewGuid(), g, l, detached.PersonId, detached.PlacementId, branches[0].PlacementId, rank.Revision, rank.Evidence));
        var succession = new SuccessionApplication(new IsolatedSuccessionStore(db));
        var tiao = new TiaoApplication(new IsolatedTiaoStore(db));
        var heirSource = descendants[1]; var tiaoSource = descendants[2];
        var heirCheck = await succession.PreviewAsync(g, l, heirSource.PersonId, heirSource.PlacementId, branches[1].PlacementId);
        var tiaoCheck = await tiao.PreviewAsync(g, l, tiaoSource.PersonId, tiaoSource.PlacementId, branches[2].PlacementId);
        Assert.NotNull(heirCheck); Assert.NotNull(tiaoCheck);
        Assert.NotNull(await branchApp.PreviewAttachAsync(g, l, detached.PersonId, detached.PlacementId, branches[1].PlacementId));
        await using (var c = db.OpenContext())
        {
            Assert.Equal(14, await c.People.CountAsync()); Assert.Equal(13, await c.Placements.CountAsync());
            Assert.Equal(12, await c.BiologicalParents.CountAsync(x => x.Role == ParentRole.Father)); Assert.Equal(3, await c.BiologicalParents.CountAsync(x => x.Role == ParentRole.Mother)); Assert.Single(await c.SpouseUnions.ToListAsync());
        }
        output.WriteLine("样本：14 人（含配偶），13 位置；3 世、3 房、生父关系 12 条、生母关系 3 条，1 条婚配；普通来源已拆支。无已建嗣祧位置。");
        var search = new SearchLocationApplication(new IsolatedSearchLocationStore(db));
        foreach (var operation in new[] { "branch", "succession", "tiao" })
        {
            var source = operation == "branch" ? detached : operation == "succession" ? heirSource : tiaoSource;
            for (var run = 1; run <= 3; run++)
            {
                var watch = Stopwatch.StartNew();
                var rows = await search.SearchAttachCandidatesAsync(g, l, source.PersonId, operation, "");
                var read = watch.Elapsed.TotalMilliseconds;
                var result = await AttachCandidateEvaluator.EvaluateAsync(rows, async (id, ct) =>
                {
                    if (operation == "branch") await branchApp.PreviewAttachAsync(g, l, source.PersonId, source.PlacementId, id, ct);
                    else if (operation == "succession") await succession.PreviewAsync(g, l, source.PersonId, source.PlacementId, id, ct);
                    else await tiao.PreviewAsync(g, l, source.PersonId, source.PlacementId, id, ct);
                });
                var total = watch.Elapsed.TotalMilliseconds;
                var available = result.Count(x => x.Status == AttachCandidateStatus.Available);
                var rejected = result.Count(x => x.Status == AttachCandidateStatus.Rejected);
                var unknown = result.Count(x => x.Status == AttachCandidateStatus.Unverified);
                output.WriteLine($"{operation} 第{run}次: 候选={rows.Count}, 可选={available}, 拒绝={rejected}, 未核实={unknown}; 读取={read:F1}ms, 核实={total-read:F1}ms, 合计={total:F1}ms");
                Assert.True(available > 0); Assert.Equal(0, unknown);
                if (operation == "branch") Assert.Contains(rows, x => x.PersonId == branches[0].PersonId);
                else Assert.DoesNotContain(rows, x => x.PersonId == branches[0].PersonId);
            }
        }
    }
}
