namespace ZupuPaiBan.Services;

// The complete placement forest is validated before visibility is computed.
internal sealed class V1PlacementProjection
{
    private readonly Dictionary<Guid, Guid?> _parents;

    public V1PlacementProjection(IEnumerable<(Guid Id, Guid? Parent)> placements)
    {
        _parents = new();
        foreach (var (id, parent) in placements)
            if (id == Guid.Empty || !_parents.TryAdd(id, parent))
                throw new InvalidOperationException("位置为空或重复。");
        foreach (var id in _parents.Keys)
            PathToRoot(id);
    }

    // Target first, root last. Missing or cyclic parents must never become implicit roots.
    public IReadOnlyList<Guid> PathToRoot(Guid id)
    {
        var path = new List<Guid>();
        var seen = new HashSet<Guid>();
        Guid? current = id;
        while (current is Guid position)
        {
            if (!seen.Add(position)) throw new InvalidOperationException("位置存在循环。");
            if (!_parents.TryGetValue(position, out var parent)) throw new InvalidOperationException("父位置不存在。");
            path.Add(position);
            current = parent;
        }
        return path;
    }

    public HashSet<Guid> Visible(IReadOnlySet<Guid> collapsed)
    {
        var visible = new HashSet<Guid>();
        foreach (var id in _parents.Keys)
            if (PathToRoot(id).Skip(1).All(parent => !collapsed.Contains(parent))) visible.Add(id);
        return visible;
    }

    // Each edge is identified by the child placement, not the person's identity.
    public HashSet<Guid> PathEdges(Guid selected)
        => PathToRoot(selected).SkipLast(1).ToHashSet();

    public IReadOnlyList<Guid> AncestorsToExpand(Guid target, bool includeTarget)
    {
        var path = PathToRoot(target);
        return (includeTarget ? path : path.Skip(1)).Reverse().ToArray();
    }
}
