namespace PuJiang.V1.Application;

public readonly record struct AttachCandidateContext(Guid GenealogyId, Guid LineageId, Guid SourcePersonId,
    Guid SourcePlacementId, string Operation, string Query);
public readonly record struct AttachCandidateRequest(AttachCandidateContext Context, long Sequence);

// The caller still cancels work where possible; this guards late completion after cancellation.
public sealed class AttachCandidateRequestGate
{
    private readonly object _sync = new();
    private long _sequence;
    private AttachCandidateRequest? _current;

    public AttachCandidateRequest Begin(AttachCandidateContext context)
    {
        lock (_sync)
        {
            var request = new AttachCandidateRequest(context, ++_sequence);
            _current = request;
            return request;
        }
    }

    public bool IsCurrent(AttachCandidateRequest request)
    {
        lock (_sync) return _current == request;
    }

    public void Invalidate()
    {
        lock (_sync) { ++_sequence; _current = null; }
    }
}
