using PuJiang.V1.Application;
using Xunit;

namespace PuJiang.Tests;

public sealed class V1AttachCandidateRequestGateTests
{
    [Fact]
    public async Task Late_query_cannot_replace_newer_results_or_reopen_closed_context()
    {
        var gate = new AttachCandidateRequestGate();
        var context = new AttachCandidateContext(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "birth", "甲");
        var old = gate.Begin(context);
        var releaseOld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldResult = Task.Run(async () => { await releaseOld.Task; return gate.IsCurrent(old); });
        var current = gate.Begin(context with { Query = "乙" });
        Assert.True(gate.IsCurrent(current));
        releaseOld.SetResult();
        Assert.False(await oldResult);
        gate.Invalidate();
        Assert.False(gate.IsCurrent(current));
        var next = gate.Begin(context with { LineageId = Guid.NewGuid() });
        Assert.False(gate.IsCurrent(old));
        Assert.True(gate.IsCurrent(next));
    }
}
