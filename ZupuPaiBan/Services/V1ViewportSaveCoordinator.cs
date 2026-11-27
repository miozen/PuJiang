using PuJiang.V1.Persistence;

namespace ZupuPaiBan.Services;

internal enum ViewportSaveResult { Saved, Failed, Unknown, Conflict }

// One instance is bound to one sample, lineage and view for its entire lifetime.
internal sealed class V1ViewportSaveCoordinator(IsolatedViewportStore store, Guid genealogy, Guid lineage, string viewMode, long revision)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private long _revision = revision;
    private long _latestSequence;
    private long _savedSequence;
    private (double Scale, double X, double Y) _latest;
    private ViewportCommand? _unconfirmed;
    private long _unconfirmedSequence;
    private bool _conflicted;

    public void Capture(double scale, double x, double y)
    {
        _latest = (scale, x, y);
        _latestSequence++;
    }

    public async Task<ViewportSaveResult> FlushAsync(bool retryConflict = false)
    {
        await _gate.WaitAsync();
        try
        {
            while (true)
            {
                if (_conflicted)
                {
                    if (!retryConflict) return ViewportSaveResult.Conflict;
                    try { _revision = (await store.ReadAsync(genealogy, lineage, viewMode))?.Revision ?? 0; }
                    catch { return ViewportSaveResult.Conflict; }
                    _conflicted = false; retryConflict = false;
                }
                if (_unconfirmed is not null)
                {
                    bool committed;
                    try { committed = await store.HasReceiptAsync(_unconfirmed); }
                    catch { return ViewportSaveResult.Unknown; }
                    if (committed) { _revision = _unconfirmed.ExpectedRevision + 1; _savedSequence = _unconfirmedSequence; }
                    _unconfirmed = null;
                    if (!committed)
                    {
                        try
                        {
                            var current = await store.ReadAsync(genealogy, lineage, viewMode);
                            if ((current?.Revision ?? 0) != _revision) { _conflicted = true; return ViewportSaveResult.Conflict; }
                        }
                        catch { return ViewportSaveResult.Failed; }
                        return ViewportSaveResult.Failed;
                    }
                }
                if (_savedSequence == _latestSequence) return ViewportSaveResult.Saved;
                var value = _latest; var sequence = _latestSequence;
                var command = new ViewportCommand(Guid.NewGuid(), genealogy, lineage, viewMode, _revision, value.Scale, value.X, value.Y);
                try { await store.SaveAsync(command); }
                catch
                {
                    _unconfirmed = command; _unconfirmedSequence = sequence;
                    continue;
                }
                _revision++; _savedSequence = sequence;
            }
        }
        finally { _gate.Release(); }
    }
}
