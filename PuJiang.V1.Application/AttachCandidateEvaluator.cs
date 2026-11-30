namespace PuJiang.V1.Application;

public enum AttachCandidateStatus { Available, Rejected, Unverified }
public sealed record AttachCandidateEvaluation(SearchLocation Location, AttachCandidateStatus Status, string? Reason);

// Bounded independent previews. Each preview retains its own transaction and validation.
public static class AttachCandidateEvaluator
{
    public static async Task<IReadOnlyList<AttachCandidateEvaluation>> EvaluateAsync(
        IReadOnlyList<SearchLocation> locations, Func<Guid, CancellationToken, Task> validate,
        CancellationToken cancellationToken = default)
    {
        using var slots = new SemaphoreSlim(4);
        async Task<AttachCandidateEvaluation> Evaluate(SearchLocation location)
        {
            await slots.WaitAsync(cancellationToken);
            try
            {
                await validate(location.PlacementId, cancellationToken);
                return new(location, AttachCandidateStatus.Available, null);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                return AttachCandidateRejection.Code(error) is not null
                    ? new(location, AttachCandidateStatus.Rejected, error.Message)
                    : new(location, AttachCandidateStatus.Unverified, "暂无法核实，请重试。");
            }
            finally { slots.Release(); }
        }
        return await Task.WhenAll(locations.Select(Evaluate));
    }
}
