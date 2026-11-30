using PuJiang.V1.Application;
using PuJiang.V1.Persistence;
using PuJiang.Domain;
using Microsoft.EntityFrameworkCore;
using Xunit.Abstractions;
using Xunit;

namespace PuJiang.Tests;

public sealed class V1AttachCandidateEvaluatorTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(12)]
    [InlineData(100)]
    public async Task Controlled_sample_checks_real_candidate_previews(int targets)
    {
        using var db = IsolatedTestDatabase.CreateNew();
        var g = Guid.NewGuid(); var l = Guid.NewGuid(); var source = Guid.NewGuid(); var place = Guid.NewGuid();
        await using (var c = db.OpenContext())
        {
            await c.Database.EnsureCreatedAsync(); c.Genealogies.Add(new(g, "虚构", "冯")); c.Lineages.Add(new(l, g, "虚构"));
            var p = new Person(source, l, "冯来源", PersonSex.Male); p.SetGeneration(3); c.People.Add(p); c.Placements.Add(new Placement(place, l, source));
            for (var i = 0; i < targets; i++) { var id = Guid.NewGuid(); var target = new Person(id, l, "冯目标" + i, PersonSex.Male); target.SetGeneration(1); c.People.Add(target); c.Placements.Add(new Placement(Guid.NewGuid(), l, id)); }
            await c.SaveChangesAsync();
        }
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var rows = await new SearchLocationApplication(new IsolatedSearchLocationStore(db)).SearchPlacementsAsync(g, l, "");
        var branch = new BranchApplication(new IsolatedBranchStore(db));
        var result = await AttachCandidateEvaluator.EvaluateAsync(rows, async (id, ct) => { await branch.PreviewAttachAsync(g, l, source, place, id, ct); });
        output.WriteLine($"虚构位置 {rows.Count}，预览次数 {rows.Count}，读取与核实耗时 {watch.ElapsedMilliseconds} ms；并发上限 4。");
        Assert.Equal(targets, result.Count(x => x.Status == AttachCandidateStatus.Available));
        Assert.Single(result, x => x.Status == AttachCandidateStatus.Rejected);
    }
    [Fact]
    public async Task Batch_distinguishes_target_rejection_from_unknown_and_limits_parallelism()
    {
        var ids = Enumerable.Range(0, 10).Select(_ => Guid.NewGuid()).ToArray();
        var rows = ids.Select(id => new SearchLocation(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), id, null, null, "虚构", "证据")).ToArray();
        var active = 0; var peak = 0;
        var result = await AttachCandidateEvaluator.EvaluateAsync(rows, async (id, ct) =>
        {
            var now = Interlocked.Increment(ref active);
            int seen; do { seen = peak; if (seen >= now) break; } while (Interlocked.CompareExchange(ref peak, now, seen) != seen);
            try
            {
                await Task.Delay(10, ct);
                if (id == ids[1]) throw AttachCandidateRejection.Create("self", "不能选择本人。");
                if (id == ids[2]) throw new InvalidOperationException("来源或数据库异常");
            }
            finally { Interlocked.Decrement(ref active); }
        });
        Assert.Equal(AttachCandidateStatus.Available, result[0].Status);
        Assert.Equal(AttachCandidateStatus.Rejected, result[1].Status);
        Assert.Contains("本人", result[1].Reason);
        Assert.Equal(AttachCandidateStatus.Unverified, result[2].Status);
        Assert.DoesNotContain("来源", result[2].Reason);
        Assert.InRange(peak, 2, 4);
    }
}
